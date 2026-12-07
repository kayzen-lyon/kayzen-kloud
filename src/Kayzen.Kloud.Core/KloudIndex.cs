// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using Microsoft.Data.Sqlite;

namespace Kayzen.Kloud.Core;

/// <summary>
/// Index du lecteur : arborescence gardée en mémoire (l'Explorateur l'interroge des centaines de fois par seconde)
/// et enregistrée au fil de l'eau dans une base SQLite locale, avec la file des opérations Telegram.
/// Toutes les méthodes sont sûres entre fils d'exécution.
/// </summary>
public sealed class KloudIndex : IDisposable
{
    private readonly Lock _gate = new();
    private readonly SqliteConnection _db;
    private readonly Dictionary<string, Entry> _entries = new(KloudPath.Comparer);
    private readonly Dictionary<string, SortedSet<string>> _children = new(KloudPath.Comparer);
    private readonly Dictionary<string, long> _folders = new(KloudPath.Comparer);

    public KloudIndex(string databasePath)
    {
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString());
        _db.Open();
        Execute("""
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=NORMAL;
            CREATE TABLE IF NOT EXISTS entries(path TEXT PRIMARY KEY COLLATE NOCASE, is_dir INTEGER, size INTEGER,
                created INTEGER, modified INTEGER, file_id TEXT, origin INTEGER, state INTEGER, marker_folder INTEGER, marker_msg INTEGER);
            CREATE TABLE IF NOT EXISTS parts(file_id TEXT, idx INTEGER, offset INTEGER, length INTEGER, folder_id INTEGER,
                message_id INTEGER, locator TEXT, PRIMARY KEY(file_id, idx));
            CREATE TABLE IF NOT EXISTS folders(top TEXT PRIMARY KEY COLLATE NOCASE, id INTEGER);
            CREATE TABLE IF NOT EXISTS ops(id INTEGER PRIMARY KEY AUTOINCREMENT, kind INTEGER, target TEXT, data TEXT,
                attempts INTEGER, not_before INTEGER);
            CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT);
            """);
        Load();
    }

    /// <summary>Clé du canal racine dans la table des canaux.</summary>
    private const string RootFolderKey = "";

    private long _version;

    public event Action? Changed;

    /// <summary>Compteur de modifications : la synchronisation l'utilise pour savoir si le lecteur a bougé pendant qu'elle lisait Telegram.</summary>
    public long Version => Interlocked.Read(ref _version);

    // ----- Arborescence -------------------------------------------------------------------------

    public Entry? Get(string path)
    {
        var normalized = KloudPath.Normalize(path);
        lock (_gate)
        {
            return _entries.GetValueOrDefault(normalized);
        }
    }

    public IReadOnlyList<Entry> Children(string path)
    {
        var normalized = KloudPath.Normalize(path);
        lock (_gate)
        {
            return _children.TryGetValue(normalized, out var names)
                ? names.Select(n => _entries[n]).ToList()
                : [];
        }
    }

    public IReadOnlyList<Entry> Descendants(string path)
    {
        var normalized = KloudPath.Normalize(path);
        lock (_gate)
        {
            return _entries.Values.Where(e => e.Path != normalized && KloudPath.IsSameOrInside(e.Path, normalized)).ToList();
        }
    }

    public Entry? FindByFileId(string fileId)
    {
        lock (_gate)
        {
            return _entries.Values.FirstOrDefault(e => e.FileId == fileId);
        }
    }

    public IReadOnlyList<Entry> Snapshot()
    {
        lock (_gate)
        {
            return _entries.Values.ToList();
        }
    }

    /// <summary>Volume occupé par les fichiers Kayzen Kloud (hors discussions synchronisées).</summary>
    public long UsedBytes()
    {
        lock (_gate)
        {
            return _entries.Values.Where(e => !e.IsDirectory && e.Origin == EntryOrigin.Kloud).Sum(e => e.Size);
        }
    }

    public (int Files, int Folders) Count()
    {
        lock (_gate)
        {
            var kloud = _entries.Values.Where(e => e.Origin == EntryOrigin.Kloud && e.Path != KloudPath.Root).ToList();
            return (kloud.Count(e => !e.IsDirectory), kloud.Count(e => e.IsDirectory));
        }
    }

    /// <summary>Ajoute ou remplace une entrée (le dossier parent doit exister).</summary>
    public void Upsert(Entry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            UpsertCore(entry with { Path = KloudPath.Normalize(entry.Path) }, tx);
            tx.Commit();
        }

        Interlocked.Increment(ref _version);
        Changed?.Invoke();
    }

    /// <summary>Supprime une entrée et tout ce qu'elle contient ; renvoie les entrées supprimées.</summary>
    public IReadOnlyList<Entry> RemoveTree(string path)
    {
        var normalized = KloudPath.Normalize(path);
        List<Entry> removed;
        lock (_gate)
        {
            removed = _entries.Values.Where(e => KloudPath.IsSameOrInside(e.Path, normalized) && e.Path != KloudPath.Root).ToList();
            using var tx = _db.BeginTransaction();
            foreach (var entry in removed.OrderByDescending(e => e.Path.Length))
            {
                RemoveCore(entry, tx);
            }

            tx.Commit();
        }

        Interlocked.Increment(ref _version);
        Changed?.Invoke();
        return removed;
    }

    /// <summary>Renomme ou déplace une entrée avec son contenu ; renvoie les couples (ancienne, nouvelle).</summary>
    public IReadOnlyList<(Entry Old, Entry New)> MoveTree(string from, string to)
    {
        var source = KloudPath.Normalize(from);
        var target = KloudPath.Normalize(to);
        var moved = new List<(Entry, Entry)>();
        lock (_gate)
        {
            var items = _entries.Values.Where(e => KloudPath.IsSameOrInside(e.Path, source)).OrderBy(e => e.Path.Length).ToList();
            using var tx = _db.BeginTransaction();
            foreach (var entry in items.OrderByDescending(e => e.Path.Length))
            {
                RemoveCore(entry, tx);
            }

            foreach (var entry in items)
            {
                var renamed = entry with { Path = KloudPath.Normalize(target + entry.Path[source.Length..]) };
                UpsertCore(renamed, tx);
                moved.Add((entry, renamed));
            }

            tx.Commit();
        }

        Interlocked.Increment(ref _version);
        Changed?.Invoke();
        return moved;
    }

    /// <summary>
    /// Remplace toutes les entrées d'une origine par l'état relu sur Telegram, en gardant les fichiers locaux
    /// pas encore envoyés (et les dossiers qui les contiennent).
    /// </summary>
    public void ReplaceAll(EntryOrigin origin, IEnumerable<Entry> fresh, string scope)
    {
        ArgumentNullException.ThrowIfNull(fresh);
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            var pending = _entries.Values.Where(e => e.State == EntryState.Pending).ToList();
            var stale = _entries.Values
                .Where(e => e.Origin == origin && e.Path != KloudPath.Root && !KloudPath.Comparer.Equals(e.Path, scope)
                            && KloudPath.IsSameOrInside(e.Path, scope) && e.State == EntryState.Remote)
                .Where(e => !(e.IsDirectory && pending.Any(p => KloudPath.IsSameOrInside(p.Path, e.Path))))
                .OrderByDescending(e => e.Path.Length)
                .ToList();
            foreach (var entry in stale)
            {
                RemoveCore(entry, tx);
            }

            foreach (var entry in fresh.OrderBy(e => e.Path.Length))
            {
                var path = KloudPath.Normalize(entry.Path);
                if (_entries.TryGetValue(path, out var existing) && existing.State == EntryState.Pending)
                {
                    continue; // La version locale, plus récente, sera envoyée et remplacera celle de Telegram.
                }

                EnsureParents(path, origin, tx);
                UpsertCore(entry with { Path = path }, tx);
            }

            tx.Commit();
        }

        Interlocked.Increment(ref _version);
        Changed?.Invoke();
    }

    /// <summary>Crée les dossiers intermédiaires manquants (cas d'un fichier relu dont le dossier n'a pas de message).</summary>
    public void EnsureParents(string path, EntryOrigin origin)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            EnsureParents(KloudPath.Normalize(path), origin, tx);
            tx.Commit();
        }
    }

    private void EnsureParents(string path, EntryOrigin origin, SqliteTransaction tx)
    {
        var parent = KloudPath.Parent(path);
        if (parent == KloudPath.Root || _entries.ContainsKey(parent))
        {
            return;
        }

        EnsureParents(parent, origin, tx);
        var now = DateTime.UtcNow;
        UpsertCore(new Entry { Path = parent, IsDirectory = true, Created = now, Modified = now, Origin = origin }, tx);
    }

    private void UpsertCore(Entry entry, SqliteTransaction tx)
    {
        if (_entries.TryGetValue(entry.Path, out var previous) && previous.FileId is not null && previous.FileId != entry.FileId)
        {
            Execute("DELETE FROM parts WHERE file_id=$f", tx, ("$f", previous.FileId));
        }

        _entries[entry.Path] = entry;
        if (entry.Path != KloudPath.Root)
        {
            var parent = KloudPath.Parent(entry.Path);
            if (!_children.TryGetValue(parent, out var set))
            {
                _children[parent] = set = new SortedSet<string>(KloudPath.Comparer);
            }

            set.Add(entry.Path);
        }

        if (entry.Path == KloudPath.Root || (entry.Origin == EntryOrigin.Mirror && entry.IsDirectory && KloudPath.Segments(entry.Path).Length == 1))
        {
            return; // Racines virtuelles, recréées à chaque démarrage.
        }

        Execute("""
            INSERT OR REPLACE INTO entries(path,is_dir,size,created,modified,file_id,origin,state,marker_folder,marker_msg)
            VALUES($p,$d,$s,$c,$m,$f,$o,$st,$mf,$mm)
            """, tx,
            ("$p", entry.Path), ("$d", entry.IsDirectory ? 1 : 0), ("$s", entry.Size), ("$c", entry.Created.ToUniversalTime().Ticks),
            ("$m", entry.Modified.ToUniversalTime().Ticks), ("$f", entry.FileId), ("$o", (int)entry.Origin), ("$st", (int)entry.State),
            ("$mf", entry.MarkerFolderId), ("$mm", entry.MarkerMessageId));

        if (entry.FileId is not null)
        {
            Execute("DELETE FROM parts WHERE file_id=$f", tx, ("$f", entry.FileId));
            foreach (var part in entry.Parts)
            {
                Execute("INSERT INTO parts(file_id,idx,offset,length,folder_id,message_id,locator) VALUES($f,$i,$o,$l,$fo,$mi,$lo)", tx,
                    ("$f", entry.FileId), ("$i", part.Index), ("$o", part.Offset), ("$l", part.Length), ("$fo", part.FolderId),
                    ("$mi", part.MessageId), ("$lo", part.Locator));
            }
        }
    }

    private void RemoveCore(Entry entry, SqliteTransaction tx)
    {
        _entries.Remove(entry.Path);
        _children.Remove(entry.Path);
        if (_children.TryGetValue(KloudPath.Parent(entry.Path), out var siblings))
        {
            siblings.Remove(entry.Path);
        }

        Execute("DELETE FROM entries WHERE path=$p", tx, ("$p", entry.Path));
        if (entry.FileId is not null)
        {
            Execute("DELETE FROM parts WHERE file_id=$f", tx, ("$f", entry.FileId));
        }
    }

    private void Load()
    {
        var now = DateTime.UtcNow;
        _entries[KloudPath.Root] = new Entry { Path = KloudPath.Root, IsDirectory = true, Created = now, Modified = now };
        var mirrorRoot = KloudPath.Combine(KloudPath.Root, KloudPath.MirrorFolder);
        _entries[mirrorRoot] = new Entry { Path = mirrorRoot, IsDirectory = true, Created = now, Modified = now, Origin = EntryOrigin.Mirror };
        _children[KloudPath.Root] = new SortedSet<string>(KloudPath.Comparer) { mirrorRoot };

        var parts = new Dictionary<string, List<Part>>();
        using (var cmd = _db.CreateCommand())
        {
            cmd.CommandText = "SELECT file_id,idx,offset,length,folder_id,message_id,locator FROM parts ORDER BY file_id,idx";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var fileId = reader.GetString(0);
                if (!parts.TryGetValue(fileId, out var list))
                {
                    parts[fileId] = list = [];
                }

                list.Add(new Part(reader.GetInt32(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetInt32(5), reader.GetString(6)));
            }
        }

        using (var cmd = _db.CreateCommand())
        {
            cmd.CommandText = "SELECT path,is_dir,size,created,modified,file_id,origin,state,marker_folder,marker_msg FROM entries ORDER BY length(path)";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var fileId = reader.IsDBNull(5) ? null : reader.GetString(5);
                var entry = new Entry
                {
                    Path = reader.GetString(0),
                    IsDirectory = reader.GetInt32(1) == 1,
                    Size = reader.GetInt64(2),
                    Created = new DateTime(reader.GetInt64(3), DateTimeKind.Utc),
                    Modified = new DateTime(reader.GetInt64(4), DateTimeKind.Utc),
                    FileId = fileId,
                    Origin = (EntryOrigin)reader.GetInt32(6),
                    State = (EntryState)reader.GetInt32(7),
                    MarkerFolderId = reader.GetInt64(8),
                    MarkerMessageId = reader.GetInt32(9),
                    Parts = fileId is not null && parts.TryGetValue(fileId, out var list) ? list : [],
                };
                _entries[entry.Path] = entry;
                var parent = KloudPath.Parent(entry.Path);
                if (!_children.TryGetValue(parent, out var set))
                {
                    _children[parent] = set = new SortedSet<string>(KloudPath.Comparer);
                }

                set.Add(entry.Path);
            }
        }

        using (var cmd = _db.CreateCommand())
        {
            cmd.CommandText = "SELECT top,id FROM folders";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                _folders[reader.GetString(0)] = reader.GetInt64(1);
            }
        }
    }

    // ----- Canaux -------------------------------------------------------------------------------

    public long? FolderId(string? topName)
    {
        lock (_gate)
        {
            return _folders.TryGetValue(topName ?? RootFolderKey, out var id) ? id : null;
        }
    }

    public void SetFolder(string? topName, long id)
    {
        lock (_gate)
        {
            _folders[topName ?? RootFolderKey] = id;
            Execute("INSERT OR REPLACE INTO folders(top,id) VALUES($t,$i)", null, ("$t", topName ?? RootFolderKey), ("$i", id));
        }
    }

    public void RemoveFolder(string? topName)
    {
        lock (_gate)
        {
            _folders.Remove(topName ?? RootFolderKey);
            Execute("DELETE FROM folders WHERE top=$t", null, ("$t", topName ?? RootFolderKey));
        }
    }

    public void ReplaceFolders(IEnumerable<RemoteFolder> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            _folders.Clear();
            Execute("DELETE FROM folders", tx);
            foreach (var folder in folders)
            {
                _folders[folder.TopName ?? RootFolderKey] = folder.Id;
                Execute("INSERT OR REPLACE INTO folders(top,id) VALUES($t,$i)", tx, ("$t", folder.TopName ?? RootFolderKey), ("$i", folder.Id));
            }

            tx.Commit();
        }
    }

    public RemoteFolder? FolderById(long id)
    {
        lock (_gate)
        {
            foreach (var (top, folderId) in _folders)
            {
                if (folderId == id)
                {
                    return new RemoteFolder(id, top.Length == 0 ? null : top);
                }
            }

            return null;
        }
    }

    // ----- File des opérations -------------------------------------------------------------------

    public void Enqueue(OperationKind kind, string target, string data = "", TimeSpan delay = default)
    {
        lock (_gate)
        {
            Execute("INSERT INTO ops(kind,target,data,attempts,not_before) VALUES($k,$t,$d,0,$n)", null,
                ("$k", (int)kind), ("$t", target), ("$d", data), ("$n", (DateTime.UtcNow + delay).Ticks));
        }

        Interlocked.Increment(ref _version);
        Changed?.Invoke();
    }

    /// <summary>
    /// Prochaine opération : la plus ancienne qui est prête, pour qu'un fichier resté ouvert ne bloque pas les autres.
    /// Sinon la plus ancienne en attente.
    /// </summary>
    public Operation? PeekOperation()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT id,kind,target,data,attempts,not_before FROM ops ORDER BY (not_before > $now), id LIMIT 1";
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.Ticks);
            using var reader = cmd.ExecuteReader();
            return reader.Read()
                ? new Operation(reader.GetInt64(0), (OperationKind)reader.GetInt32(1), reader.GetString(2), reader.GetString(3),
                    reader.GetInt32(4), new DateTime(reader.GetInt64(5), DateTimeKind.Utc))
                : null;
        }
    }

    public void CompleteOperation(long id)
    {
        lock (_gate)
        {
            Execute("DELETE FROM ops WHERE id=$i", null, ("$i", id));
        }

        Interlocked.Increment(ref _version);
        Changed?.Invoke();
    }

    public void PostponeOperation(long id, TimeSpan delay)
    {
        lock (_gate)
        {
            Execute("UPDATE ops SET attempts=attempts+1, not_before=$n WHERE id=$i", null, ("$i", id), ("$n", (DateTime.UtcNow + delay).Ticks));
        }
    }

    /// <summary>Repousse un envoi encore en cours d'écriture (le fichier vient d'être modifié).</summary>
    public void DelayUploads(string fileId, TimeSpan delay)
    {
        lock (_gate)
        {
            Execute("UPDATE ops SET not_before=$n WHERE kind=$k AND target=$t", null,
                ("$n", (DateTime.UtcNow + delay).Ticks), ("$k", (int)OperationKind.Upload), ("$t", fileId));
        }
    }

    public bool HasOperation(OperationKind kind, string target)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM ops WHERE kind=$k AND target=$t LIMIT 1";
            cmd.Parameters.AddWithValue("$k", (int)kind);
            cmd.Parameters.AddWithValue("$t", target);
            return cmd.ExecuteScalar() is not null;
        }
    }

    public int PendingOperations()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM ops";
            return Convert.ToInt32(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    // ----- Valeurs diverses ----------------------------------------------------------------------

    public string? GetMeta(string key)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT value FROM meta WHERE key=$k";
            cmd.Parameters.AddWithValue("$k", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    public void SetMeta(string key, string value)
    {
        lock (_gate)
        {
            Execute("INSERT OR REPLACE INTO meta(key,value) VALUES($k,$v)", null, ("$k", key), ("$v", value));
        }
    }

    /// <summary>Efface tout (déconnexion du compte Telegram).</summary>
    public void Reset()
    {
        lock (_gate)
        {
            Execute("DELETE FROM entries; DELETE FROM parts; DELETE FROM folders; DELETE FROM ops; DELETE FROM meta;");
            _entries.Clear();
            _children.Clear();
            _folders.Clear();
            Load();
        }

        Interlocked.Increment(ref _version);
        Changed?.Invoke();
    }

    private void Execute(string sql, SqliteTransaction? tx = null, params (string Name, object? Value)[] parameters)
    {
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        cmd.ExecuteNonQuery();
    }

    public void Dispose() => _db.Dispose();
}
