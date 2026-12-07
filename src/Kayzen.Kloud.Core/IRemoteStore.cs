// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

namespace Kayzen.Kloud.Core;

/// <summary>Canal Telegram qui porte un dossier de premier niveau (TopName null = canal racine « Kayzen Kloud »).</summary>
public sealed record RemoteFolder(long Id, string? TopName);

/// <summary>Message lu dans un canal Kayzen Kloud.</summary>
public sealed record RemoteItem(int MessageId, string? Caption, string? Locator, long MediaSize);

/// <summary>Morceau envoyé : message créé et moyen de le relire.</summary>
public sealed record RemoteUpload(int MessageId, string Locator);

/// <summary>Discussion Telegram que l'utilisateur peut synchroniser dans le dossier « Telegram ».</summary>
public sealed record RemoteChat(long Id, string Title, string Kind);

/// <summary>Fichier, photo ou vidéo trouvé dans une discussion synchronisée.</summary>
public sealed record RemoteMedia(int MessageId, string FileName, long Size, DateTime Date, string Locator);

/// <summary>Résultat d'une lecture : la référence du fichier peut avoir été renouvelée par Telegram.</summary>
public readonly record struct ReadResult(int Count, string? RenewedLocator);

/// <summary>
/// Stockage distant. L'implémentation réelle parle à Telegram ; les tests utilisent une version en mémoire.
/// </summary>
public interface IRemoteStore
{
    Task<IReadOnlyList<RemoteFolder>> ListFoldersAsync(CancellationToken ct);

    Task<RemoteFolder> CreateFolderAsync(string? topName, CancellationToken ct);

    Task RenameFolderAsync(RemoteFolder folder, string newTopName, CancellationToken ct);

    Task DeleteFolderAsync(RemoteFolder folder, CancellationToken ct);

    Task<RemoteUpload> UploadAsync(RemoteFolder folder, Stream content, string fileName, string caption, IProgress<long>? progress, CancellationToken ct);

    Task<int> PostTextAsync(RemoteFolder folder, string caption, CancellationToken ct);

    Task EditCaptionAsync(RemoteFolder folder, int messageId, string caption, CancellationToken ct);

    /// <summary>Transfère des messages vers un autre canal (sans renvoyer le contenu) puis supprime les originaux.</summary>
    Task<IReadOnlyList<RemoteUpload>> MoveAsync(RemoteFolder source, RemoteFolder destination, IReadOnlyList<int> messageIds, CancellationToken ct);

    Task DeleteMessagesAsync(RemoteFolder folder, IReadOnlyList<int> messageIds, CancellationToken ct);

    Task<IReadOnlyList<RemoteItem>> ScanFolderAsync(RemoteFolder folder, CancellationToken ct);

    /// <summary>Lit au plus <see cref="Chunking.BlockSize"/> octets à une position alignée sur un bloc.</summary>
    Task<ReadResult> ReadAsync(string locator, long offset, Memory<byte> buffer, CancellationToken ct);

    Task<IReadOnlyList<RemoteChat>> ListChatsAsync(CancellationToken ct);

    Task<IReadOnlyList<RemoteMedia>> ScanChatAsync(long chatId, CancellationToken ct);
}
