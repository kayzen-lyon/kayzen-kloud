// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kayzen.Kloud.Core;
using TL;
using WTelegram;

namespace Kayzen.Kloud.Telegram;

/// <summary>Où relire un fichier sur Telegram (sérialisé dans l'index local).</summary>
internal sealed record Locator
{
    /// <summary>« d » document, « p » photo.</summary>
    [JsonPropertyName("k")] public string Kind { get; init; } = "d";

    [JsonPropertyName("id")] public long Id { get; init; }

    [JsonPropertyName("ah")] public long AccessHash { get; init; }

    [JsonPropertyName("fr")] public byte[] FileReference { get; init; } = [];

    [JsonPropertyName("dc")] public int DcId { get; init; }

    /// <summary>Taille de photo demandée (la plus grande).</summary>
    [JsonPropertyName("ts")] public string? ThumbSize { get; init; }

    /// <summary>Discussion du message : « c » canal, « g » groupe, « u » utilisateur, « s » messages enregistrés.</summary>
    [JsonPropertyName("pk")] public string PeerKind { get; init; } = "c";

    [JsonPropertyName("pid")] public long PeerId { get; init; }

    [JsonPropertyName("pah")] public long PeerAccessHash { get; init; }

    [JsonPropertyName("m")] public int MessageId { get; init; }
}

[JsonSerializable(typeof(Locator))]
internal sealed partial class LocatorJsonContext : JsonSerializerContext;

/// <summary>
/// Stockage Kayzen Kloud sur Telegram : un canal privé par dossier de premier niveau
/// (« Kloud · Nom »), un canal « Kayzen Kloud » pour la racine, un message par morceau de fichier.
/// </summary>
public sealed class TelegramRemoteStore(TelegramAccount account) : IRemoteStore
{
    public const string RootTitle = "Kayzen Kloud";
    public const string FolderPrefix = "Kloud · ";
    private const string About = "Lecteur Kayzen Kloud (kayzen-lyon.com). Ne modifiez pas les légendes des messages : elles décrivent vos fichiers.";

    private readonly ConcurrentDictionary<long, Channel> _channels = new();
    private readonly ConcurrentDictionary<int, Client> _dcClients = new();

    private Client Client => account.Client;

    // ----- Canaux -------------------------------------------------------------------------------

    public async Task<IReadOnlyList<RemoteFolder>> ListFoldersAsync(CancellationToken ct)
    {
        var chats = await Client.Messages_GetAllChats().ConfigureAwait(false);
        var folders = new List<RemoteFolder>();
        foreach (var channel in chats.chats.Values.OfType<Channel>())
        {
            if (!channel.IsActive || !channel.flags.HasFlag(Channel.Flags.creator) || !channel.flags.HasFlag(Channel.Flags.broadcast))
            {
                continue;
            }

            string? top;
            if (channel.title == RootTitle)
            {
                top = null;
            }
            else if (channel.title.StartsWith(FolderPrefix, StringComparison.Ordinal) && channel.title.Length > FolderPrefix.Length)
            {
                top = KloudPath.SafeName(channel.title[FolderPrefix.Length..]);
            }
            else
            {
                continue;
            }

            _channels[channel.id] = channel;
            folders.Add(new RemoteFolder(channel.id, top));
        }

        // Doublon (créé depuis deux PC à la fois) : le plus ancien canal sert de référence.
        return folders.GroupBy(f => f.TopName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(f => f.Id).First())
            .ToList();
    }

    public async Task<RemoteFolder> CreateFolderAsync(string? topName, CancellationToken ct)
    {
        var title = topName is null ? RootTitle : FolderPrefix + topName;
        var updates = await Client.Channels_CreateChannel(title, About, broadcast: true).ConfigureAwait(false);
        var channel = updates.Chats.Values.OfType<Channel>().First();
        _channels[channel.id] = channel;
        KloudLog.Info("Canal privé créé : " + title);
        return new RemoteFolder(channel.id, topName);
    }

    public async Task RenameFolderAsync(RemoteFolder folder, string newTopName, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var channel = await ChannelAsync(folder.Id).ConfigureAwait(false);
        await Client.Channels_EditTitle(channel, FolderPrefix + newTopName).ConfigureAwait(false);
    }

    public async Task DeleteFolderAsync(RemoteFolder folder, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var channel = await ChannelAsync(folder.Id).ConfigureAwait(false);
        await Client.Channels_DeleteChannel(channel).ConfigureAwait(false);
        _channels.TryRemove(folder.Id, out _);
    }

    // ----- Messages -----------------------------------------------------------------------------

    public async Task<RemoteUpload> UploadAsync(RemoteFolder folder, Stream content, string fileName, string caption, IProgress<long>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var channel = await ChannelAsync(folder.Id).ConfigureAwait(false);
        var file = await Client.UploadFileAsync(content, fileName, (sent, _) => progress?.Report(sent)).ConfigureAwait(false);

        // Toujours en « fichier » : Telegram ne recompresse ni les photos ni les vidéos.
        var media = new InputMediaUploadedDocument
        {
            file = file,
            mime_type = "application/octet-stream",
            attributes = [new DocumentAttributeFilename { file_name = fileName }],
            flags = InputMediaUploadedDocument.Flags.force_file,
        };
        var message = await Client.SendMessageAsync(channel, caption, media).ConfigureAwait(false);
        var locator = LocatorFor(message, PeerOf(channel)) ?? throw new IOException("Telegram n'a pas renvoyé le fichier envoyé.");
        return new RemoteUpload(message.id, locator);
    }

    public async Task<int> PostTextAsync(RemoteFolder folder, string caption, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var channel = await ChannelAsync(folder.Id).ConfigureAwait(false);
        var message = await Client.SendMessageAsync(channel, caption).ConfigureAwait(false);
        return message.id;
    }

    public async Task EditCaptionAsync(RemoteFolder folder, int messageId, string caption, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var channel = await ChannelAsync(folder.Id).ConfigureAwait(false);
        try
        {
            await Client.Messages_EditMessage(channel, messageId, caption).ConfigureAwait(false);
        }
        catch (RpcException ex) when (ex.Message == "MESSAGE_NOT_MODIFIED")
        {
            // Légende déjà à jour.
        }
    }

    public async Task<IReadOnlyList<RemoteUpload>> MoveAsync(RemoteFolder source, RemoteFolder destination, IReadOnlyList<int> messageIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(messageIds);
        var from = await ChannelAsync(source.Id).ConfigureAwait(false);
        var to = await ChannelAsync(destination.Id).ConfigureAwait(false);
        var forwarded = await Client.ForwardMessagesAsync(from, messageIds.ToArray(), to, drop_author: true).ConfigureAwait(false);
        if (forwarded.Length != messageIds.Count)
        {
            throw new IOException("Transfert incomplet entre deux canaux Telegram.");
        }

        var result = forwarded
            .Select(m => new RemoteUpload(m.id, LocatorFor(m, PeerOf(to)) ?? throw new IOException("Message transféré sans fichier.")))
            .ToList();
        await Client.Channels_DeleteMessages(from, messageIds.ToArray()).ConfigureAwait(false);
        return result;
    }

    public async Task DeleteMessagesAsync(RemoteFolder folder, IReadOnlyList<int> messageIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(messageIds);
        Channel channel;
        try
        {
            channel = await ChannelAsync(folder.Id).ConfigureAwait(false);
        }
        catch (KeyNotFoundException)
        {
            return; // Canal déjà supprimé : les messages n'existent plus.
        }

        foreach (var batch in messageIds.Chunk(100))
        {
            await Client.Channels_DeleteMessages(channel, batch).ConfigureAwait(false);
        }
    }

    public async Task<IReadOnlyList<RemoteItem>> ScanFolderAsync(RemoteFolder folder, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var channel = await ChannelAsync(folder.Id).ConfigureAwait(false);
        var peer = PeerOf(channel);
        var items = new List<RemoteItem>();
        await foreach (var message in HistoryAsync(channel, ct).ConfigureAwait(false))
        {
            var (size, _) = MediaInfo(message);
            items.Add(new RemoteItem(message.id, message.message, LocatorFor(message, peer), size));
        }

        return items;
    }

    // ----- Lecture des fichiers -----------------------------------------------------------------

    public async Task<ReadResult> ReadAsync(string locator, long offset, Memory<byte> buffer, CancellationToken ct)
    {
        var current = JsonSerializer.Deserialize(locator, LocatorJsonContext.Default.Locator) ?? throw new InvalidDataException("Référence de fichier illisible.");
        string? renewed = null;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var count = await ReadBlockAsync(current, offset, buffer).ConfigureAwait(false);
                return new ReadResult(count, renewed);
            }
            catch (RpcException ex) when (attempt == 0 && ex.Message.StartsWith("FILE_REFERENCE_", StringComparison.Ordinal))
            {
                // Les références de fichier de Telegram expirent : on relit le message pour en obtenir une neuve.
                current = await RefreshAsync(current).ConfigureAwait(false);
                renewed = JsonSerializer.Serialize(current, LocatorJsonContext.Default.Locator);
            }
        }
    }

    private async Task<int> ReadBlockAsync(Locator locator, long offset, Memory<byte> buffer)
    {
        InputFileLocationBase location = locator.Kind == "p"
            ? new InputPhotoFileLocation { id = locator.Id, access_hash = locator.AccessHash, file_reference = locator.FileReference, thumb_size = locator.ThumbSize ?? "y" }
            : new InputDocumentFileLocation { id = locator.Id, access_hash = locator.AccessHash, file_reference = locator.FileReference, thumb_size = string.Empty };

        var client = await ClientForDcAsync(locator.DcId).ConfigureAwait(false);
        Upload_FileBase result;
        try
        {
            result = await client.Upload_GetFile(location, offset, Chunking.BlockSize).ConfigureAwait(false);
        }
        catch (RpcException ex) when (ex.Message.StartsWith("FILE_MIGRATE_", StringComparison.Ordinal))
        {
            var dc = int.Parse(ex.Message["FILE_MIGRATE_".Length..], CultureInfo.InvariantCulture);
            _dcClients[locator.DcId] = await Client.GetClientForDC(-dc, true).ConfigureAwait(false);
            result = await _dcClients[locator.DcId].Upload_GetFile(location, offset, Chunking.BlockSize).ConfigureAwait(false);
        }

        if (result is not Upload_File file)
        {
            throw new IOException("Réponse inattendue de Telegram pendant la lecture.");
        }

        var count = Math.Min(file.bytes.Length, buffer.Length);
        file.bytes.AsSpan(0, count).CopyTo(buffer.Span);
        return count;
    }

    /// <summary>Client du centre de données qui héberge le fichier (découvert au premier FILE_MIGRATE).</summary>
    private Task<Client> ClientForDcAsync(int dcId) =>
        Task.FromResult(_dcClients.TryGetValue(dcId, out var cached) ? cached : Client);

    private async Task<Locator> RefreshAsync(Locator locator)
    {
        Messages_MessagesBase messages = locator.PeerKind == "c"
            ? await Client.Channels_GetMessages(new InputChannel(locator.PeerId, locator.PeerAccessHash), [new InputMessageID { id = locator.MessageId }]).ConfigureAwait(false)
            : await Client.Messages_GetMessages([new InputMessageID { id = locator.MessageId }]).ConfigureAwait(false);
        var message = messages.Messages.OfType<Message>().FirstOrDefault(m => m.id == locator.MessageId)
                      ?? throw new FileNotFoundException("Le message Telegram de ce fichier a été supprimé.");
        var fresh = LocatorFor(message, locator) ?? throw new FileNotFoundException("Le fichier n'est plus attaché à son message Telegram.");
        return JsonSerializer.Deserialize(fresh, LocatorJsonContext.Default.Locator)!;
    }

    // ----- Discussions synchronisées (dossier « Telegram ») ---------------------------------------

    public async Task<IReadOnlyList<RemoteChat>> ListChatsAsync(CancellationToken ct)
    {
        var dialogs = await Client.Messages_GetAllDialogs().ConfigureAwait(false);
        var chats = new List<RemoteChat> { new(account.UserId, "Messages enregistrés", "Vous") };
        foreach (var dialog in dialogs.Dialogs)
        {
            switch (dialogs.UserOrChat(dialog.Peer))
            {
                case User user when user.id != account.UserId:
                    chats.Add(new RemoteChat(user.id, (user.first_name + " " + user.last_name).Trim() is { Length: > 0 } n ? n : "@" + user.username,
                        user.IsBot ? "Robot" : "Contact"));
                    break;
                case Channel channel when channel.IsActive && !IsKloudChannel(channel):
                    chats.Add(new RemoteChat(channel.id, channel.title, channel.IsChannel ? "Canal" : "Groupe"));
                    _channels[channel.id] = channel;
                    break;
                case Chat chat when chat.IsActive:
                    chats.Add(new RemoteChat(chat.id, chat.title, "Groupe"));
                    break;
            }
        }

        _dialogs = dialogs;
        return chats;
    }

    private Messages_Dialogs? _dialogs;

    public async Task<IReadOnlyList<RemoteMedia>> ScanChatAsync(long chatId, CancellationToken ct)
    {
        var peer = await PeerForChatAsync(chatId).ConfigureAwait(false);
        var origin = PeerInfo(peer, chatId);
        var medias = new List<RemoteMedia>();
        await foreach (var message in HistoryAsync(peer, ct).ConfigureAwait(false))
        {
            var (size, name) = MediaInfo(message);
            if (name is null || LocatorFor(message, origin) is not { } locator)
            {
                continue;
            }

            medias.Add(new RemoteMedia(message.id, name, size, message.date, locator));
        }

        return medias;
    }

    private async Task<InputPeer> PeerForChatAsync(long chatId)
    {
        if (chatId == account.UserId)
        {
            return InputPeer.Self;
        }

        if (_channels.TryGetValue(chatId, out var channel))
        {
            return channel;
        }

        _dialogs ??= await Client.Messages_GetAllDialogs().ConfigureAwait(false);
        foreach (var dialog in _dialogs.Dialogs)
        {
            if (_dialogs.UserOrChat(dialog.Peer) is { } info && info.ID == chatId)
            {
                return info.ToInputPeer();
            }
        }

        throw new KeyNotFoundException("Discussion introuvable : elle a peut-être été quittée.");
    }

    // ----- Outils -------------------------------------------------------------------------------

    private async IAsyncEnumerable<Message> HistoryAsync(InputPeer peer, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var offsetId = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var page = await Client.Messages_GetHistory(peer, offsetId, limit: 100).ConfigureAwait(false);
            if (page.Messages.Length == 0)
            {
                yield break;
            }

            foreach (var message in page.Messages.OfType<Message>())
            {
                yield return message;
            }

            offsetId = page.Messages[^1].ID;
        }
    }

    private async Task<Channel> ChannelAsync(long id)
    {
        if (_channels.TryGetValue(id, out var channel))
        {
            return channel;
        }

        await ListFoldersAsync(CancellationToken.None).ConfigureAwait(false);
        return _channels.TryGetValue(id, out channel) ? channel : throw new KeyNotFoundException("Canal Telegram introuvable : " + id);
    }

    private static bool IsKloudChannel(Channel channel) =>
        channel.title == RootTitle || channel.title.StartsWith(FolderPrefix, StringComparison.Ordinal);

    private static Locator PeerOf(Channel channel) =>
        new() { PeerKind = "c", PeerId = channel.id, PeerAccessHash = channel.access_hash };

    private static Locator PeerInfo(InputPeer peer, long chatId) => peer switch
    {
        InputPeerChannel c => new Locator { PeerKind = "c", PeerId = c.channel_id, PeerAccessHash = c.access_hash },
        InputPeerUser u => new Locator { PeerKind = "u", PeerId = u.user_id, PeerAccessHash = u.access_hash },
        InputPeerChat g => new Locator { PeerKind = "g", PeerId = g.chat_id },
        _ => new Locator { PeerKind = "s", PeerId = chatId },
    };

    /// <summary>Référence de lecture du fichier joint à un message, ou null s'il n'y en a pas.</summary>
    private static string? LocatorFor(Message message, Locator peer)
    {
        Locator? locator = message.media switch
        {
            MessageMediaDocument { document: Document d } => peer with
            {
                Kind = "d", Id = d.id, AccessHash = d.access_hash, FileReference = d.file_reference, DcId = d.dc_id, MessageId = message.id,
            },
            MessageMediaPhoto { photo: Photo p } when Largest(p) is { } size => peer with
            {
                Kind = "p", Id = p.id, AccessHash = p.access_hash, FileReference = p.file_reference, DcId = p.dc_id,
                ThumbSize = size.Type, MessageId = message.id,
            },
            _ => null,
        };
        return locator is null ? null : JsonSerializer.Serialize(locator, LocatorJsonContext.Default.Locator);
    }

    /// <summary>Taille et nom de fichier du média joint (null si le message n'a pas de fichier).</summary>
    private static (long Size, string? Name) MediaInfo(Message message) => message.media switch
    {
        MessageMediaDocument { document: Document d } => (d.size, DocumentName(d, message)),
        MessageMediaPhoto { photo: Photo p } when Largest(p) is { } size =>
            (size.FileSize, string.Create(CultureInfo.InvariantCulture, $"photo_{message.date:yyyy-MM-dd_HH-mm-ss}_{message.id}.jpg")),
        _ => (0, null),
    };

    private static string DocumentName(Document document, Message message)
    {
        var name = document.attributes?.OfType<DocumentAttributeFilename>().FirstOrDefault()?.file_name;
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        var extension = document.mime_type switch
        {
            "video/mp4" => ".mp4",
            "video/quicktime" => ".mov",
            "audio/ogg" => ".ogg",
            "audio/mpeg" => ".mp3",
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            "application/pdf" => ".pdf",
            _ => ".bin",
        };
        var kind = document.mime_type?.Split('/')[0] switch
        {
            "video" => "video",
            "audio" => "audio",
            "image" => "image",
            _ => "fichier",
        };
        return string.Create(CultureInfo.InvariantCulture, $"{kind}_{message.date:yyyy-MM-dd_HH-mm-ss}_{message.id}{extension}");
    }

    private static PhotoSizeBase? Largest(Photo photo) =>
        photo.sizes?.Where(s => s is PhotoSize or PhotoSizeProgressive).MaxBy(s => s.FileSize);
}
