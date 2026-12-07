// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Globalization;

namespace Kayzen.Kloud.Core;

/// <summary>Discussion Telegram choisie par l'utilisateur pour apparaître dans le dossier « Telegram ».</summary>
public sealed record MirrorChat(long Id, string Title);

public sealed record SyncReport(int KloudFiles, int MirrorFiles, bool KloudSkipped, DateTime FinishedUtc);

/// <summary>
/// Relit Telegram pour mettre le lecteur à jour : fichiers ajoutés depuis un autre PC, discussions synchronisées.
/// Les fichiers locaux pas encore envoyés ne sont jamais écrasés.
/// </summary>
public sealed class SyncService(KloudIndex index, IRemoteStore remote, RemoteWorker worker)
{
    private int _running;

    public bool IsRunning => Volatile.Read(ref _running) == 1;

    public async Task<SyncReport?> SyncAsync(IReadOnlyList<MirrorChat> chats, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(chats);
        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            return null; // Une synchronisation est déjà en cours.
        }

        try
        {
            var kloudFiles = 0;
            var skipped = true;

            // Tant que des modifications locales attendent d'être envoyées, relire Telegram les ferait réapparaître.
            if (worker.IsIdle)
            {
                var version = index.Version;
                var folders = await remote.ListFoldersAsync(ct).ConfigureAwait(false);
                var fresh = new List<Entry>();
                foreach (var folder in folders)
                {
                    if (folder.TopName is { } top && KloudPath.Comparer.Equals(top, KloudPath.MirrorFolder))
                    {
                        continue;
                    }

                    var items = await remote.ScanFolderAsync(folder, ct).ConfigureAwait(false);
                    fresh.AddRange(BuildFolder(folder, items));
                }

                if (index.Version == version && worker.IsIdle)
                {
                    index.ReplaceFolders(folders);
                    index.ReplaceAll(EntryOrigin.Kloud, fresh, KloudPath.Root);
                    kloudFiles = fresh.Count(e => !e.IsDirectory);
                    skipped = false;
                }
            }

            var mirror = new List<Entry>();
            foreach (var chat in chats)
            {
                var medias = await remote.ScanChatAsync(chat.Id, ct).ConfigureAwait(false);
                mirror.AddRange(BuildMirror(chat, medias, mirror));
            }

            index.ReplaceAll(EntryOrigin.Mirror, mirror, KloudPath.Combine(KloudPath.Root, KloudPath.MirrorFolder));
            index.SetMeta("last-sync", DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            return new SyncReport(kloudFiles, mirror.Count(e => !e.IsDirectory), skipped, DateTime.UtcNow);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>Reconstruit les entrées d'un canal à partir des légendes de ses messages.</summary>
    internal static IEnumerable<Entry> BuildFolder(RemoteFolder folder, IReadOnlyList<RemoteItem> items)
    {
        var now = DateTime.UtcNow;
        var result = new Dictionary<string, Entry>(KloudPath.Comparer);
        if (folder.TopName is { } top)
        {
            var path = KloudPath.FromFolder(top, string.Empty);
            result[path] = new Entry { Path = path, IsDirectory = true, Created = now, Modified = now };
        }

        var files = new Dictionary<string, List<(RemoteItem Item, CaptionData Data)>>();
        foreach (var item in items)
        {
            var data = CaptionCodec.Decode(item.Caption);
            if (data is null)
            {
                continue;
            }

            if (data.DirectoryPath is { } directory)
            {
                var path = KloudPath.FromFolder(folder.TopName, directory);
                if (path != KloudPath.Root)
                {
                    result[path] = new Entry
                    {
                        Path = path,
                        IsDirectory = true,
                        Created = CaptionCodec.FromMs(data.CreatedMs),
                        Modified = CaptionCodec.FromMs(data.ModifiedMs),
                        MarkerFolderId = folder.Id,
                        MarkerMessageId = item.MessageId,
                    };
                }
            }
            else if (data.FileId is { } fileId && item.Locator is not null)
            {
                if (!files.TryGetValue(fileId, out var list))
                {
                    files[fileId] = list = [];
                }

                list.Add((item, data));
            }
        }

        foreach (var (fileId, list) in files)
        {
            var first = list.OrderByDescending(x => x.Item.MessageId).First().Data;
            var byIndex = list.GroupBy(x => x.Data.PartIndex).Select(g => g.OrderByDescending(x => x.Item.MessageId).First()).OrderBy(x => x.Data.PartIndex).ToList();
            if (byIndex.Count != first.PartCount || byIndex.Select(x => x.Data.PartIndex).Where((p, i) => p != i).Any())
            {
                continue; // Envoi interrompu : morceaux manquants, le fichier est ignoré.
            }

            var parts = byIndex.Select((x, i) =>
            {
                var end = i + 1 < byIndex.Count ? byIndex[i + 1].Data.Offset : first.Size;
                return new Part(x.Data.PartIndex, x.Data.Offset, end - x.Data.Offset, folder.Id, x.Item.MessageId, x.Item.Locator!);
            }).ToList();

            var path = KloudPath.FromFolder(folder.TopName, first.FilePath!);
            var entry = new Entry
            {
                Path = path,
                Size = first.Size,
                Created = CaptionCodec.FromMs(first.CreatedMs),
                Modified = CaptionCodec.FromMs(first.ModifiedMs),
                FileId = fileId,
                State = EntryState.Remote,
                Parts = parts,
            };

            // Deux versions au même endroit (deux PC) : la plus récente l'emporte.
            if (!result.TryGetValue(path, out var other) || (!other.IsDirectory && other.Modified < entry.Modified))
            {
                result[path] = entry;
            }
        }

        return result.Values;
    }

    internal static IEnumerable<Entry> BuildMirror(MirrorChat chat, IReadOnlyList<RemoteMedia> medias, IReadOnlyCollection<Entry> already)
    {
        var mirrorRoot = KloudPath.Combine(KloudPath.Root, KloudPath.MirrorFolder);
        var title = KloudPath.SafeName(chat.Title);
        var folder = KloudPath.Combine(mirrorRoot, title);
        if (already.Any(e => KloudPath.Comparer.Equals(e.Path, folder)))
        {
            folder = KloudPath.Combine(mirrorRoot, string.Create(CultureInfo.InvariantCulture, $"{title} ({chat.Id})"));
        }

        var now = DateTime.UtcNow;
        var entries = new List<Entry> { new() { Path = folder, IsDirectory = true, Created = now, Modified = now, Origin = EntryOrigin.Mirror } };
        var names = new HashSet<string>(KloudPath.Comparer);
        foreach (var media in medias.OrderBy(m => m.MessageId))
        {
            var name = KloudPath.SafeName(media.FileName);
            if (!names.Add(name))
            {
                name = string.Create(CultureInfo.InvariantCulture,
                    $"{Path.GetFileNameWithoutExtension(name)} ({media.MessageId}){Path.GetExtension(name)}");
                names.Add(name);
            }

            var fileId = string.Create(CultureInfo.InvariantCulture, $"tg-{chat.Id}-{media.MessageId}");
            entries.Add(new Entry
            {
                Path = KloudPath.Combine(folder, name),
                Size = media.Size,
                Created = media.Date,
                Modified = media.Date,
                FileId = fileId,
                Origin = EntryOrigin.Mirror,
                State = EntryState.Remote,
                Parts = [new Part(0, 0, media.Size, chat.Id, media.MessageId, media.Locator)],
            });
        }

        return entries;
    }
}
