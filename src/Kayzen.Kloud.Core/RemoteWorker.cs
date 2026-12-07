// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Globalization;

namespace Kayzen.Kloud.Core;

/// <summary>État de l'envoi en cours, affiché par l'application.</summary>
public sealed record TransferStatus(string? FileName, long Sent, long Total, int Queued, string? LastError);

/// <summary>
/// Rejoue sur Telegram, une par une et dans l'ordre, les opérations faites sur le lecteur.
/// En cas d'échec (réseau coupé, limite de Telegram), l'opération est retentée plus tard ;
/// un fichier en attente d'envoi n'est jamais abandonné.
/// </summary>
public sealed class RemoteWorker : IDisposable
{
    private static readonly TimeSpan[] Backoff =
    [
        TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10),
    ];

    private readonly KloudEngine _engine;
    private readonly KloudIndex _index;
    private readonly IRemoteStore _remote;
    private readonly SemaphoreSlim _wake = new(0);
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private string? _lastError;

    public RemoteWorker(KloudEngine engine, IRemoteStore remote)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engine = engine;
        _index = engine.Index;
        _remote = remote;
        _index.Changed += () => _wake.Release();
    }

    public event Action<TransferStatus>? StatusChanged;

    /// <summary>Vrai quand plus rien n'attend d'être envoyé (la synchronisation peut alors relire Telegram).</summary>
    public bool IsIdle => _index.PendingOperations() == 0;

    public void Start()
    {
        if (_loop is not null)
        {
            return;
        }

        _stop = new CancellationTokenSource();
        _loop = Task.Run(() => RunAsync(_stop.Token));
    }

    public async Task StopAsync()
    {
        if (_stop is null || _loop is null)
        {
            return;
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _loop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        _stop.Dispose();
        _stop = null;
        _loop = null;
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var op = _index.PeekOperation();
            if (op is null)
            {
                Report(null, 0, 0);
                await _wake.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                continue;
            }

            var wait = op.NotBefore - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait < TimeSpan.FromSeconds(5) ? wait : TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                continue;
            }

            try
            {
                var done = await ExecuteAsync(op, ct).ConfigureAwait(false);
                if (done)
                {
                    _index.CompleteOperation(op.Id);
                    _lastError = null;
                }
                else
                {
                    _index.PostponeOperation(op.Id, TimeSpan.FromSeconds(3));
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (PathTooLongException ex)
            {
                // Erreur définitive : réessayer ne changerait rien.
                KloudLog.Error($"Opération abandonnée ({op.Kind} {op.Target})", ex);
                _lastError = ex.Message;
                _index.CompleteOperation(op.Id);
            }
#pragma warning disable CA1031 // Toute autre erreur (réseau, Telegram) : on réessaie plus tard, sans jamais perdre l'opération.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                KloudLog.Error($"Échec de {op.Kind} {op.Target} (tentative {op.Attempts + 1})", ex);
                _lastError = ex.Message;
                _index.PostponeOperation(op.Id, Backoff[Math.Min(op.Attempts, Backoff.Length - 1)]);
                Report(null, 0, 0);
            }
        }
    }

    private Task<bool> ExecuteAsync(Operation op, CancellationToken ct) => op.Kind switch
    {
        OperationKind.Upload => UploadAsync(op.Target, ct),
        OperationKind.Relocate => RelocateAsync(op.Target, ct),
        OperationKind.DeleteMessages => DeleteMessagesAsync(op, ct),
        OperationKind.DirectoryMarker => MarkDirectoryAsync(op.Target, ct),
        OperationKind.RenameFolder => RenameFolderAsync(op, ct),
        OperationKind.DeleteFolder => DeleteFolderAsync(op, ct),
        _ => Task.FromResult(true),
    };

    // ----- Envoi d'un fichier -------------------------------------------------------------------

    private async Task<bool> UploadAsync(string fileId, CancellationToken ct)
    {
        var entry = _index.FindByFileId(fileId);
        var staging = _engine.StagingPath(fileId);
        if (entry is null || entry.State == EntryState.Remote)
        {
            if (entry is null && !_engine.HasWriters(fileId))
            {
                KloudEngine.TryDeleteFile(staging);
            }

            return true;
        }

        if (_engine.HasWriters(fileId))
        {
            return false; // Encore ouvert en écriture : on attend sa fermeture.
        }

        if (!File.Exists(staging))
        {
            KloudLog.Error("Contenu local introuvable, fichier retiré du lecteur : " + entry.Path);
            _index.RemoveTree(entry.Path);
            return true;
        }

        var uploadedPath = entry.Path;
        var top = KloudPath.TopFolder(uploadedPath, isDirectory: false);
        var folder = await EnsureFolderAsync(top, ct).ConfigureAwait(false);
        var within = KloudPath.WithinFolder(uploadedPath, top);
        var parts = new List<Part>();

        _engine.UploadingFileId = fileId;
        try
        {
            using var stream = new FileStream(staging, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 1 << 16, FileOptions.SequentialScan);
            var size = stream.Length;
            var plan = Chunking.Plan(size);
            long sentBefore = 0;
            foreach (var (index, offset, length) in plan)
            {
                var caption = CaptionCodec.Encode(new CaptionData
                {
                    FilePath = within,
                    FileId = fileId,
                    Size = size,
                    PartIndex = index,
                    PartCount = plan.Count,
                    Offset = offset,
                    CreatedMs = CaptionCodec.ToMs(entry.Created),
                    ModifiedMs = CaptionCodec.ToMs(entry.Modified),
                });
                var name = plan.Count == 1
                    ? entry.Name
                    : string.Create(CultureInfo.InvariantCulture, $"{entry.Name}.part{index + 1:000}");
                var baseSent = sentBefore;
                var progress = new Progress<long>(sent => Report(entry.Name, baseSent + sent, size));
                using var window = new SubStream(stream, offset, length);
                var uploaded = await _remote.UploadAsync(folder, window, name, caption, progress, ct).ConfigureAwait(false);
                parts.Add(new Part(index, offset, length, folder.Id, uploaded.MessageId, uploaded.Locator));
                sentBefore += length;
            }

            // Le fichier a pu être supprimé, remplacé ou déplacé pendant l'envoi.
            var current = _index.FindByFileId(fileId);
            if (current is null)
            {
                await _remote.DeleteMessagesAsync(folder, parts.Select(p => p.MessageId).ToList(), ct).ConfigureAwait(false);
                KloudEngine.TryDeleteFile(staging);
                return true;
            }

            _index.Upsert(current with { State = EntryState.Remote, Parts = parts, Size = size });
            if (!KloudPath.Comparer.Equals(current.Path, uploadedPath))
            {
                _index.Enqueue(OperationKind.Relocate, fileId);
            }

            KloudLog.Info($"Envoyé : {current.Path} ({size} octets, {parts.Count} morceau(x))");
        }
        finally
        {
            _engine.UploadingFileId = null;
        }

        KloudEngine.TryDeleteFile(staging);
        return true;
    }

    // ----- Déplacement, renommage -----------------------------------------------------------------

    private async Task<bool> RelocateAsync(string fileId, CancellationToken ct)
    {
        var entry = _index.FindByFileId(fileId);
        if (entry is null || entry.State == EntryState.Pending || entry.Parts.Count == 0)
        {
            return true; // L'envoi, encore à venir, utilisera le nouveau chemin.
        }

        var top = KloudPath.TopFolder(entry.Path, isDirectory: false);
        var folder = await EnsureFolderAsync(top, ct).ConfigureAwait(false);
        var parts = entry.Parts.ToList();

        foreach (var group in parts.Where(p => p.FolderId != folder.Id).GroupBy(p => p.FolderId).ToList())
        {
            var source = new RemoteFolder(group.Key, null);
            var moving = group.OrderBy(p => p.Index).ToList();
            var moved = await _remote.MoveAsync(source, folder, moving.Select(p => p.MessageId).ToList(), ct).ConfigureAwait(false);
            for (var i = 0; i < moving.Count; i++)
            {
                var updated = moving[i] with { FolderId = folder.Id, MessageId = moved[i].MessageId, Locator = moved[i].Locator };
                parts[parts.FindIndex(p => p.Index == updated.Index)] = updated;
            }
        }

        var within = KloudPath.WithinFolder(entry.Path, top);
        foreach (var part in parts)
        {
            var caption = CaptionCodec.Encode(new CaptionData
            {
                FilePath = within,
                FileId = fileId,
                Size = entry.Size,
                PartIndex = part.Index,
                PartCount = parts.Count,
                Offset = part.Offset,
                CreatedMs = CaptionCodec.ToMs(entry.Created),
                ModifiedMs = CaptionCodec.ToMs(entry.Modified),
            });
            await _remote.EditCaptionAsync(folder, part.MessageId, caption, ct).ConfigureAwait(false);
        }

        var latest = _index.FindByFileId(fileId);
        if (latest is not null)
        {
            _index.Upsert(latest with { Parts = parts });
        }

        return true;
    }

    private async Task<bool> MarkDirectoryAsync(string path, CancellationToken ct)
    {
        var entry = _index.Get(path);
        if (entry is not { IsDirectory: true } || entry.IsReadOnly)
        {
            return true;
        }

        var top = KloudPath.TopFolder(entry.Path, isDirectory: true);
        var folder = await EnsureFolderAsync(top, ct).ConfigureAwait(false);
        if (KloudPath.Segments(entry.Path).Length == 1)
        {
            return true; // Un dossier de premier niveau, c'est le canal lui-même.
        }

        var caption = CaptionCodec.Encode(new CaptionData
        {
            DirectoryPath = KloudPath.WithinFolder(entry.Path, top),
            CreatedMs = CaptionCodec.ToMs(entry.Created),
            ModifiedMs = CaptionCodec.ToMs(entry.Modified),
        });

        int messageId;
        if (entry.MarkerMessageId != 0 && entry.MarkerFolderId == folder.Id)
        {
            await _remote.EditCaptionAsync(folder, entry.MarkerMessageId, caption, ct).ConfigureAwait(false);
            messageId = entry.MarkerMessageId;
        }
        else
        {
            if (entry.MarkerMessageId != 0)
            {
                await _remote.DeleteMessagesAsync(new RemoteFolder(entry.MarkerFolderId, null), [entry.MarkerMessageId], ct).ConfigureAwait(false);
            }

            messageId = await _remote.PostTextAsync(folder, caption, ct).ConfigureAwait(false);
        }

        if (_index.Get(entry.Path) is { } latest)
        {
            _index.Upsert(latest with { MarkerFolderId = folder.Id, MarkerMessageId = messageId });
        }
        else
        {
            await _remote.DeleteMessagesAsync(folder, [messageId], ct).ConfigureAwait(false);
        }

        return true;
    }

    private async Task<bool> RenameFolderAsync(Operation op, CancellationToken ct)
    {
        var id = long.Parse(op.Target, CultureInfo.InvariantCulture);
        await _remote.RenameFolderAsync(new RemoteFolder(id, null), op.Data, ct).ConfigureAwait(false);
        return true;
    }

    private async Task<bool> DeleteFolderAsync(Operation op, CancellationToken ct)
    {
        var id = long.Parse(op.Target, CultureInfo.InvariantCulture);
        var folder = new RemoteFolder(id, null);

        // Garde-fou : un canal qui contient encore des fichiers n'est jamais supprimé.
        var items = await _remote.ScanFolderAsync(folder, ct).ConfigureAwait(false);
        if (items.Any(i => CaptionCodec.Decode(i.Caption) is not null))
        {
            if (op.Attempts < 20)
            {
                return false;
            }

            KloudLog.Error($"Canal {id} conservé : il contient encore des fichiers.");
            return true;
        }

        await _remote.DeleteFolderAsync(folder, ct).ConfigureAwait(false);
        return true;
    }

    private async Task<bool> DeleteMessagesAsync(Operation op, CancellationToken ct)
    {
        var folderId = long.Parse(op.Target, CultureInfo.InvariantCulture);
        var ids = op.Data.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToList();
        await _remote.DeleteMessagesAsync(new RemoteFolder(folderId, null), ids, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Canal du dossier de premier niveau, créé à la première utilisation.</summary>
    private async Task<RemoteFolder> EnsureFolderAsync(string? top, CancellationToken ct)
    {
        if (_index.FolderId(top) is { } id)
        {
            return new RemoteFolder(id, top);
        }

        var created = await _remote.CreateFolderAsync(top, ct).ConfigureAwait(false);
        _index.SetFolder(top, created.Id);
        return created;
    }

    private void Report(string? name, long sent, long total) =>
        StatusChanged?.Invoke(new TransferStatus(name, sent, total, _index.PendingOperations(), _lastError));

    public void Dispose() => _wake.Dispose();
}
