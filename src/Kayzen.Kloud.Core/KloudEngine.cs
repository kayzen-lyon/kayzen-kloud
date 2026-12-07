// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Collections.Concurrent;
using System.Globalization;

namespace Kayzen.Kloud.Core;

/// <summary>Fichier ouvert en écriture : son contenu est d'abord écrit sur le disque local, puis envoyé à Telegram.</summary>
public sealed class WriteHandle : IDisposable
{
    internal WriteHandle(string path, string fileId, FileStream stream)
    {
        Path = path;
        FileId = fileId;
        Stream = stream;
    }

    public string Path { get; internal set; }

    public string FileId { get; }

    internal FileStream Stream { get; }

    /// <summary>Taille actuelle du contenu local.</summary>
    public long Length => Stream.Length;

    public bool Modified { get; internal set; }

    public void Dispose() => Stream.Dispose();
}

/// <summary>
/// Moteur du lecteur : ce que fait chaque opération de l'Explorateur, indépendamment du pilote Dokan.
/// Les modifications sont appliquées tout de suite à l'index local, puis rejouées sur Telegram par
/// <see cref="RemoteWorker"/> dans l'ordre où elles ont été faites.
/// </summary>
public sealed class KloudEngine : IDisposable
{
    /// <summary>Espace laissé libre sur le disque local pour ne jamais le remplir.</summary>
    private const long LocalReserve = 2L << 30;

    private static readonly TimeSpan UploadDebounce = TimeSpan.FromSeconds(3);

    private readonly KloudIndex _index;
    private readonly BlockCache _cache;
    private readonly IRemoteStore _remote;
    private readonly string _stagingRoot;
    private readonly ConcurrentDictionary<string, int> _writers = new();
    private readonly ConcurrentDictionary<string, long> _liveSizes = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]>>> _inflight = new();
    private readonly SemaphoreSlim _prefetchSlots = new(4);

    public KloudEngine(KloudIndex index, BlockCache cache, IRemoteStore remote, string stagingRoot)
    {
        _index = index;
        _cache = cache;
        _remote = remote;
        _stagingRoot = stagingRoot;
        Directory.CreateDirectory(_stagingRoot);
    }

    public KloudIndex Index => _index;

    public BlockCache Cache => _cache;

    /// <summary>Lire à l'avance les blocs suivants d'un fichier (vidéos, gros fichiers).</summary>
    public bool Preload { get; set; } = true;

    /// <summary>Fichier en cours d'envoi par <see cref="RemoteWorker"/> (une nouvelle écriture le recopie d'abord).</summary>
    internal string? UploadingFileId { get; set; }

    public string StagingPath(string fileId) => Path.Combine(_stagingRoot, fileId + ".part");

    // ----- Lecture de l'arborescence ------------------------------------------------------------

    public Entry? Get(string path)
    {
        var entry = _index.Get(path);
        return entry is { FileId: not null } && _liveSizes.TryGetValue(entry.FileId, out var size) ? entry with { Size = size } : entry;
    }

    public IReadOnlyList<Entry> List(string path)
    {
        var entry = _index.Get(path) ?? throw new KloudException(KloudError.PathNotFound, path);
        if (!entry.IsDirectory)
        {
            throw new KloudException(KloudError.PathNotFound, path);
        }

        return _index.Children(path)
            .Select(e => e.FileId is not null && _liveSizes.TryGetValue(e.FileId, out var size) ? e with { Size = size } : e)
            .ToList();
    }

    // ----- Création et écriture -----------------------------------------------------------------

    public void CreateDirectory(string path)
    {
        var normalized = KloudPath.Normalize(path);
        EnsureWritable(normalized);
        ValidateName(normalized, isDirectory: true);
        RequireParentDirectory(normalized);
        if (_index.Get(normalized) is not null)
        {
            throw new KloudException(KloudError.AlreadyExists, normalized);
        }

        var now = DateTime.UtcNow;
        _index.Upsert(new Entry { Path = normalized, IsDirectory = true, Created = now, Modified = now });
        _index.Enqueue(OperationKind.DirectoryMarker, normalized);
    }

    /// <summary>Ouvre un fichier en écriture (en le créant au besoin).</summary>
    /// <param name="truncate">Vrai si le contenu existant est remplacé (copie dans l'Explorateur, « Enregistrer sous »).</param>
    public WriteHandle OpenWrite(string path, bool truncate)
    {
        var normalized = KloudPath.Normalize(path);
        EnsureWritable(normalized);
        var existing = _index.Get(normalized);
        if (existing is { IsDirectory: true })
        {
            throw new KloudException(KloudError.AccessDenied, normalized);
        }

        if (existing is null)
        {
            ValidateName(normalized, isDirectory: false);
            RequireParentDirectory(normalized);
        }

        EnsureLocalSpace(0);
        var now = DateTime.UtcNow;
        string fileId;

        if (existing is { State: EntryState.Pending, FileId: not null } && existing.FileId != UploadingFileId)
        {
            fileId = existing.FileId;
        }
        else
        {
            // Nouvelle version : nouveau contenu local ; l'ancienne version sur Telegram sera supprimée.
            fileId = NewFileId();
            if (existing is not null && !truncate)
            {
                CopyCurrentContent(existing, StagingPath(fileId));
            }

            if (existing is { State: EntryState.Remote })
            {
                QueueDeleteParts(existing);
            }

            _index.Upsert(new Entry
            {
                Path = normalized,
                Created = existing?.Created ?? now,
                Modified = now,
                FileId = fileId,
                State = EntryState.Pending,
                Size = truncate ? 0 : existing?.Size ?? 0,
            });
        }

        var stream = new FileStream(StagingPath(fileId), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 0, FileOptions.RandomAccess); // Sans tampon : une lecture juste après une écriture voit les données.
        if (truncate)
        {
            stream.SetLength(0);
        }

        _writers.AddOrUpdate(fileId, 1, (_, n) => n + 1);
        _liveSizes[fileId] = stream.Length;
        return new WriteHandle(normalized, fileId, stream) { Modified = truncate || existing is null };
    }

    public void Write(WriteHandle handle, long offset, ReadOnlySpan<byte> data)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (offset + data.Length > handle.Stream.Length)
        {
            EnsureLocalSpace(offset + data.Length - handle.Stream.Length);
        }

        handle.Stream.Position = offset;
        handle.Stream.Write(data);
        handle.Modified = true;
        _liveSizes[handle.FileId] = handle.Stream.Length;
    }

    public void SetLength(WriteHandle handle, long length)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (length > handle.Stream.Length)
        {
            EnsureLocalSpace(length - handle.Stream.Length);
        }

        handle.Stream.SetLength(length);
        handle.Modified = true;
        _liveSizes[handle.FileId] = length;
    }

    /// <summary>Fermeture du fichier : son envoi est programmé quelques secondes plus tard.</summary>
    public void CloseWrite(WriteHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        handle.Stream.Flush();
        var length = handle.Stream.Length;
        handle.Dispose();
        var remaining = _writers.AddOrUpdate(handle.FileId, 0, (_, n) => n - 1);
        if (remaining <= 0)
        {
            _writers.TryRemove(handle.FileId, out _);
            _liveSizes.TryRemove(handle.FileId, out _);
        }

        var entry = _index.FindByFileId(handle.FileId);
        if (entry is null)
        {
            return; // Fichier supprimé pendant qu'il était ouvert.
        }

        if (handle.Modified)
        {
            _index.Upsert(entry with { Size = length, Modified = DateTime.UtcNow });
        }

        if (_index.HasOperation(OperationKind.Upload, handle.FileId))
        {
            _index.DelayUploads(handle.FileId, UploadDebounce);
        }
        else if (entry.State == EntryState.Pending)
        {
            _index.Enqueue(OperationKind.Upload, handle.FileId, delay: UploadDebounce);
        }
    }

    internal bool HasWriters(string fileId) => _writers.ContainsKey(fileId);

    public void SetTimes(string path, DateTime? created, DateTime? modified)
    {
        var entry = _index.Get(path);
        if (entry is null || entry.IsReadOnly || (created is null && modified is null))
        {
            return;
        }

        _index.Upsert(entry with { Created = created?.ToUniversalTime() ?? entry.Created, Modified = modified?.ToUniversalTime() ?? entry.Modified });
    }

    // ----- Lecture du contenu -------------------------------------------------------------------

    public int Read(string path, long offset, Span<byte> buffer, CancellationToken ct = default)
    {
        var entry = Get(path) ?? throw new KloudException(KloudError.NotFound, path);
        if (entry.IsDirectory)
        {
            throw new KloudException(KloudError.AccessDenied, path);
        }

        if (offset >= entry.Size || buffer.IsEmpty)
        {
            return 0;
        }

        var wanted = (int)Math.Min(buffer.Length, entry.Size - offset);
        if (entry.State == EntryState.Pending && entry.FileId is not null)
        {
            using var stream = new FileStream(StagingPath(entry.FileId), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Position = offset;
            return stream.Read(buffer[..wanted]);
        }

        var total = 0;
        while (total < wanted)
        {
            var position = offset + total;
            var part = Chunking.Locate(entry.Parts, position) ?? throw new KloudException(KloudError.NotFound, path);
            var inPart = position - part.Offset;
            var blockIndex = inPart / Chunking.BlockSize;
            var block = GetBlock(entry, part, blockIndex, ct);
            var inBlock = (int)(inPart - (blockIndex * Chunking.BlockSize));
            var count = Math.Min(wanted - total, block.Length - inBlock);
            if (count <= 0)
            {
                break;
            }

            block.AsSpan(inBlock, count).CopyTo(buffer[total..]);
            total += count;
        }

        if (Preload && total > 0)
        {
            PrefetchAfter(entry, offset + total);
        }

        return total;
    }

    private byte[] GetBlock(Entry entry, Part part, long blockIndex, CancellationToken ct)
    {
        var key = CacheKey(entry, part);
        var expected = (int)Math.Min(Chunking.BlockSize, part.Length - (blockIndex * Chunking.BlockSize));
        var data = new byte[expected];
        if (_cache.TryRead(key, blockIndex, data, out var cached) && cached == expected)
        {
            return data;
        }

        return FetchBlock(entry, part, blockIndex, ct).GetAwaiter().GetResult();
    }

    /// <summary>Télécharge un bloc une seule fois, même si plusieurs lectures le demandent en même temps.</summary>
    private Task<byte[]> FetchBlock(Entry entry, Part part, long blockIndex, CancellationToken ct)
    {
        var key = CacheKey(entry, part);
        var inflightKey = key + "#" + blockIndex.ToString(CultureInfo.InvariantCulture);
        var lazy = _inflight.GetOrAdd(inflightKey, k => new Lazy<Task<byte[]>>(async () =>
        {
            try
            {
                var buffer = new byte[Chunking.BlockSize];
                var result = await _remote.ReadAsync(part.Locator, blockIndex * Chunking.BlockSize, buffer, ct).ConfigureAwait(false);
                if (result.RenewedLocator is { } renewed)
                {
                    RenewLocator(entry, part, renewed);
                }

                var block = buffer.AsSpan(0, result.Count).ToArray();
                _cache.Write(key, blockIndex, block);
                return block;
            }
            finally
            {
                _inflight.TryRemove(inflightKey, out _);
            }
        }));
        return lazy.Value;
    }

    private void PrefetchAfter(Entry entry, long position)
    {
        for (var i = 0; i < 4; i++)
        {
            var next = position + ((long)i * Chunking.BlockSize);
            if (next >= entry.Size || Chunking.Locate(entry.Parts, next) is not { } part)
            {
                return;
            }

            var blockIndex = (next - part.Offset) / Chunking.BlockSize;
            if (_cache.Contains(CacheKey(entry, part), blockIndex) || !_prefetchSlots.Wait(0))
            {
                continue;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await FetchBlock(entry, part, blockIndex, CancellationToken.None).ConfigureAwait(false);
                }
#pragma warning disable CA1031 // La lecture anticipée est facultative : une erreur réseau ici est ignorée.
                catch (Exception)
#pragma warning restore CA1031
                {
                }
                finally
                {
                    _prefetchSlots.Release();
                }
            });
        }
    }

    private void RenewLocator(Entry entry, Part part, string locator)
    {
        var current = entry.FileId is null ? null : _index.FindByFileId(entry.FileId);
        if (current is null)
        {
            return;
        }

        _index.Upsert(current with { Parts = current.Parts.Select(p => p.Index == part.Index ? p with { Locator = locator } : p).ToList() });
    }

    private static string CacheKey(Entry entry, Part part) =>
        (entry.FileId ?? entry.Path) + ":" + part.Index.ToString(CultureInfo.InvariantCulture);

    /// <summary>Recopie le contenu actuel (local ou Telegram) avant une modification sur place.</summary>
    private void CopyCurrentContent(Entry entry, string destination)
    {
        EnsureLocalSpace(entry.Size);
        if (entry.State == EntryState.Pending && entry.FileId is not null)
        {
            File.Copy(StagingPath(entry.FileId), destination, overwrite: true);
            return;
        }

        using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        var buffer = new byte[Chunking.BlockSize];
        for (long position = 0; position < entry.Size;)
        {
            var read = Read(entry.Path, position, buffer);
            if (read <= 0)
            {
                throw new KloudException(KloudError.Offline, "Lecture interrompue : " + entry.Path);
            }

            output.Write(buffer, 0, read);
            position += read;
        }
    }

    // ----- Suppression et déplacement -----------------------------------------------------------

    public void DeleteFile(string path)
    {
        var entry = _index.Get(path) ?? throw new KloudException(KloudError.NotFound, path);
        if (entry.IsDirectory)
        {
            throw new KloudException(KloudError.AccessDenied, path);
        }

        EnsureWritable(entry.Path);
        _index.RemoveTree(entry.Path);
        Discard(entry);
    }

    public void DeleteDirectory(string path)
    {
        var entry = _index.Get(path) ?? throw new KloudException(KloudError.PathNotFound, path);
        if (!entry.IsDirectory || entry.Path == KloudPath.Root)
        {
            throw new KloudException(KloudError.AccessDenied, path);
        }

        EnsureWritable(entry.Path);
        if (_index.Children(entry.Path).Count > 0)
        {
            throw new KloudException(KloudError.NotEmpty, path);
        }

        _index.RemoveTree(entry.Path);
        if (entry.MarkerMessageId != 0)
        {
            QueueDelete(entry.MarkerFolderId, [entry.MarkerMessageId]);
        }

        if (KloudPath.Segments(entry.Path).Length == 1 && _index.FolderId(entry.Name) is { } folderId)
        {
            _index.RemoveFolder(entry.Name);
            _index.Enqueue(OperationKind.DeleteFolder, folderId.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Vérifie qu'un dossier peut être supprimé (appelé par l'Explorateur avant la suppression).</summary>
    public bool CanDeleteDirectory(string path) => _index.Children(path).Count == 0;

    public void Move(string from, string to, bool replace)
    {
        var source = _index.Get(from) ?? throw new KloudException(KloudError.NotFound, from);
        var target = KloudPath.Normalize(to);
        EnsureWritable(source.Path);
        EnsureWritable(target);
        if (source.Path == KloudPath.Root || KloudPath.IsSameOrInside(target, source.Path) && !KloudPath.Comparer.Equals(target, source.Path))
        {
            throw new KloudException(KloudError.AccessDenied, target);
        }

        ValidateName(target, source.IsDirectory);
        RequireParentDirectory(target);

        var caseOnly = KloudPath.Comparer.Equals(source.Path, target);
        if (!caseOnly && _index.Get(target) is { } existing)
        {
            if (!replace || existing.IsDirectory)
            {
                throw new KloudException(KloudError.AlreadyExists, target);
            }

            DeleteFile(existing.Path);
        }

        var sourceDepth = KloudPath.Segments(source.Path).Length;
        var targetDepth = KloudPath.Segments(target).Length;
        var oldTop = source.IsDirectory && sourceDepth == 1 ? source.Name : null;
        var oldFolderId = oldTop is null ? null : _index.FolderId(oldTop);

        var moved = _index.MoveTree(source.Path, target);

        // Simple renommage d'un dossier de premier niveau : seul le titre du canal change.
        if (source.IsDirectory && sourceDepth == 1 && targetDepth == 1)
        {
            var newTop = KloudPath.Name(target);
            if (oldFolderId is { } id)
            {
                _index.RemoveFolder(oldTop);
                _index.SetFolder(newTop, id);
                _index.Enqueue(OperationKind.RenameFolder, id.ToString(CultureInfo.InvariantCulture), newTop);
            }

            return;
        }

        // Le dossier change de niveau : son canal est créé ou vidé, et chaque fichier suit.
        if (source.IsDirectory && targetDepth == 1)
        {
            _index.Enqueue(OperationKind.DirectoryMarker, target);
        }

        foreach (var (old, renamed) in moved)
        {
            if (renamed.IsDirectory)
            {
                if (renamed.Path != target || targetDepth > 1)
                {
                    _index.Enqueue(OperationKind.DirectoryMarker, renamed.Path);
                }
            }
            else if (renamed.State == EntryState.Remote && renamed.FileId is not null)
            {
                _index.Enqueue(OperationKind.Relocate, renamed.FileId);
            }
        }

        if (oldFolderId is { } emptied)
        {
            _index.RemoveFolder(oldTop);
            _index.Enqueue(OperationKind.DeleteFolder, emptied.ToString(CultureInfo.InvariantCulture));
        }
    }

    private void Discard(Entry entry)
    {
        if (entry.FileId is null)
        {
            return;
        }

        _cache.Forget(entry.FileId + ":0");
        if (entry.State == EntryState.Pending)
        {
            if (!HasWriters(entry.FileId) && entry.FileId != UploadingFileId)
            {
                TryDeleteFile(StagingPath(entry.FileId));
            }

            return;
        }

        QueueDeleteParts(entry);
    }

    private void QueueDeleteParts(Entry entry)
    {
        foreach (var group in entry.Parts.GroupBy(p => p.FolderId))
        {
            QueueDelete(group.Key, group.Select(p => p.MessageId).ToList());
        }

        foreach (var part in entry.Parts)
        {
            _cache.Forget(CacheKey(entry, part));
        }
    }

    private void QueueDelete(long folderId, List<int> messageIds)
    {
        if (folderId != 0 && messageIds.Count > 0)
        {
            _index.Enqueue(OperationKind.DeleteMessages, folderId.ToString(CultureInfo.InvariantCulture),
                string.Join(',', messageIds.Select(id => id.ToString(CultureInfo.InvariantCulture))));
        }
    }

    // ----- Vérifications ------------------------------------------------------------------------

    private static void EnsureWritable(string path)
    {
        if (KloudPath.IsMirror(path))
        {
            throw new KloudException(KloudError.AccessDenied, "Le dossier « Telegram » est en lecture seule : " + path);
        }
    }

    private void RequireParentDirectory(string path)
    {
        if (_index.Get(KloudPath.Parent(path)) is not { IsDirectory: true })
        {
            throw new KloudException(KloudError.PathNotFound, path);
        }
    }

    private static void ValidateName(string path, bool isDirectory)
    {
        var name = KloudPath.Name(path);
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new KloudException(KloudError.InvalidName, path);
        }

        // Le nom d'un dossier de premier niveau devient le titre d'un canal Telegram (128 caractères au plus).
        if (isDirectory && KloudPath.Segments(path).Length == 1 && name.Length > 100)
        {
            throw new KloudException(KloudError.InvalidName, "Nom de dossier trop long (100 caractères au plus) : " + path);
        }
    }

    private void EnsureLocalSpace(long extra)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(_stagingRoot));
        if (root is null)
        {
            return;
        }

        var free = new DriveInfo(root).AvailableFreeSpace;
        if (free - extra < LocalReserve)
        {
            throw new KloudException(KloudError.DiskFull,
                "Espace insuffisant sur le disque local : les fichiers y transitent le temps d'être envoyés à Telegram.");
        }
    }

    public void Dispose() => _prefetchSlots.Dispose();

    internal static string NewFileId() => Guid.NewGuid().ToString("N");

    internal static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException ex)
        {
            KloudLog.Error("Suppression locale impossible : " + path, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            KloudLog.Error("Suppression locale impossible : " + path, ex);
        }
    }
}
