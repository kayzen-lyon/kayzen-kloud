// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

namespace Kayzen.Kloud.Core;

/// <summary>Origine d'une entrée du lecteur.</summary>
public enum EntryOrigin
{
    /// <summary>Fichier ou dossier de Kayzen Kloud (modifiable).</summary>
    Kloud = 0,

    /// <summary>Fichier d'une discussion Telegram synchronisée (lecture seule).</summary>
    Mirror = 1,
}

/// <summary>État d'un fichier par rapport à Telegram.</summary>
public enum EntryState
{
    /// <summary>Entièrement envoyé : le contenu est sur Telegram.</summary>
    Remote = 0,

    /// <summary>Contenu encore sur le disque local, en attente d'envoi.</summary>
    Pending = 1,
}

/// <summary>Un morceau de fichier stocké dans un message Telegram (2 Go maximum par message).</summary>
public sealed record Part(int Index, long Offset, long Length, long FolderId, int MessageId, string Locator);

/// <summary>Fichier ou dossier du lecteur.</summary>
public sealed record Entry
{
    public required string Path { get; init; }

    public bool IsDirectory { get; init; }

    public long Size { get; init; }

    public DateTime Created { get; init; }

    public DateTime Modified { get; init; }

    /// <summary>Identifiant stable du contenu (change à chaque nouvelle version du fichier).</summary>
    public string? FileId { get; init; }

    public EntryOrigin Origin { get; init; }

    public EntryState State { get; init; }

    /// <summary>Message « dossier » qui permet de retrouver les dossiers vides sur les autres PC.</summary>
    public long MarkerFolderId { get; init; }

    public int MarkerMessageId { get; init; }

    public IReadOnlyList<Part> Parts { get; init; } = [];

    public string Name => KloudPath.Name(Path);

    public bool IsReadOnly => Origin == EntryOrigin.Mirror || KloudPath.IsMirror(Path);
}

/// <summary>Opérations à rejouer sur Telegram, dans l'ordre, même après un redémarrage.</summary>
public enum OperationKind
{
    /// <summary>Envoyer le contenu local d'un fichier (Target = FileId).</summary>
    Upload = 0,

    /// <summary>Mettre à jour la légende ou le canal d'un fichier déplacé ou renommé (Target = FileId).</summary>
    Relocate = 1,

    /// <summary>Supprimer des messages : Target = identifiant du canal, Data = identifiants séparés par des virgules.</summary>
    DeleteMessages = 2,

    /// <summary>Créer ou mettre à jour le message d'un dossier (Target = chemin).</summary>
    DirectoryMarker = 3,

    /// <summary>Renommer un canal : Target = ancien nom de dossier, Data = nouveau nom.</summary>
    RenameFolder = 4,

    /// <summary>Supprimer un canal vide : Target = identifiant du canal.</summary>
    DeleteFolder = 5,
}

public sealed record Operation(long Id, OperationKind Kind, string Target, string Data, int Attempts, DateTime NotBefore);
