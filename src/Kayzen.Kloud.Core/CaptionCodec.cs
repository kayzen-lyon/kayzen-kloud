// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kayzen.Kloud.Core;

/// <summary>
/// Métadonnées écrites dans la légende de chaque message Telegram. C'est la seule source de vérité partagée
/// entre les PC : un autre ordinateur reconstruit tout le lecteur en relisant ces légendes.
/// </summary>
public sealed record CaptionData
{
    /// <summary>Version du format.</summary>
    [JsonPropertyName("v")]
    public int Version { get; init; } = 1;

    /// <summary>Chemin du fichier à l'intérieur du canal (dossier de premier niveau exclu).</summary>
    [JsonPropertyName("p")]
    public string? FilePath { get; init; }

    /// <summary>Chemin d'un dossier (message « dossier », sans fichier joint).</summary>
    [JsonPropertyName("d")]
    public string? DirectoryPath { get; init; }

    [JsonPropertyName("f")]
    public string? FileId { get; init; }

    /// <summary>Taille totale du fichier.</summary>
    [JsonPropertyName("s")]
    public long Size { get; init; }

    /// <summary>Numéro du morceau (à partir de 0) et nombre total de morceaux.</summary>
    [JsonPropertyName("i")]
    public int PartIndex { get; init; }

    [JsonPropertyName("n")]
    public int PartCount { get; init; } = 1;

    /// <summary>Position du morceau dans le fichier.</summary>
    [JsonPropertyName("o")]
    public long Offset { get; init; }

    /// <summary>Dates de création et de modification (millisecondes Unix).</summary>
    [JsonPropertyName("c")]
    public long CreatedMs { get; init; }

    [JsonPropertyName("m")]
    public long ModifiedMs { get; init; }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(CaptionData))]
internal sealed partial class CaptionJsonContext : JsonSerializerContext;

public static class CaptionCodec
{
    /// <summary>Repère visible dans Telegram, qui signale aussi les messages à ne pas modifier à la main.</summary>
    public const string Prefix = "#kayzenkloud ";

    /// <summary>Limite de légende de Telegram pour un compte gratuit.</summary>
    public const int MaxLength = 1024;

    public static string Encode(CaptionData data)
    {
        var text = Prefix + JsonSerializer.Serialize(data, CaptionJsonContext.Default.CaptionData);
        return text.Length <= MaxLength
            ? text
            : throw new PathTooLongException("Chemin trop long pour être enregistré sur Telegram (1 024 caractères au plus).");
    }

    public static CaptionData? Decode(string? caption)
    {
        if (caption is null || !caption.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            var data = JsonSerializer.Deserialize(caption.AsSpan(Prefix.Length), CaptionJsonContext.Default.CaptionData);
            return data is { Version: 1 } && (data.FilePath is not null || data.DirectoryPath is not null) ? data : null;
        }
        catch (JsonException)
        {
            // Légende modifiée à la main dans Telegram : le message est ignoré plutôt que d'abîmer l'index.
            return null;
        }
    }

    public static long ToMs(DateTime date) => new DateTimeOffset(date.ToUniversalTime()).ToUnixTimeMilliseconds();

    public static DateTime FromMs(long ms) => ms <= 0 ? DateTime.UtcNow : DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
}
