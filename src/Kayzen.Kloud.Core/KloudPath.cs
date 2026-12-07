// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

namespace Kayzen.Kloud.Core;

/// <summary>
/// Chemins du lecteur, toujours absolus et séparés par « \ » (« \ » = racine, « \Photos\2024\a.jpg »).
/// Les comparaisons ignorent la casse, comme Windows.
/// </summary>
public static class KloudPath
{
    public const string Root = @"\";

    /// <summary>Dossier réservé aux discussions Telegram synchronisées (lecture seule).</summary>
    public const string MirrorFolder = "Telegram";

    public static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    public static string Normalize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var parts = path.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? Root : Root + string.Join('\\', parts);
    }

    public static string Parent(string path)
    {
        var normalized = Normalize(path);
        var index = normalized.LastIndexOf('\\');
        return index <= 0 ? Root : normalized[..index];
    }

    public static string Name(string path)
    {
        var normalized = Normalize(path);
        return normalized == Root ? string.Empty : normalized[(normalized.LastIndexOf('\\') + 1)..];
    }

    public static string Combine(string parent, string name) =>
        Normalize(Normalize(parent) == Root ? Root + name : Normalize(parent) + "\\" + name);

    public static string[] Segments(string path) =>
        Normalize(path).Split('\\', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Dossier de premier niveau qui porte le canal Telegram ; null pour un fichier posé à la racine.</summary>
    public static string? TopFolder(string path, bool isDirectory)
    {
        var segments = Segments(path);
        return segments.Length switch
        {
            0 => null,
            1 => isDirectory ? segments[0] : null,
            _ => segments[0],
        };
    }

    /// <summary>Chemin à l'intérieur du canal (sans le dossier de premier niveau), écrit dans la légende Telegram.</summary>
    public static string WithinFolder(string path, string? topFolder)
    {
        var segments = Segments(path);
        return topFolder is null ? string.Join('\\', segments) : string.Join('\\', segments.Skip(1));
    }

    /// <summary>Recompose le chemin du lecteur à partir du dossier de premier niveau et du chemin dans le canal.</summary>
    public static string FromFolder(string? topFolder, string within) =>
        topFolder is null ? Normalize(within) : Normalize(topFolder + "\\" + within);

    public static bool IsSameOrInside(string path, string ancestor)
    {
        var p = Normalize(path);
        var a = Normalize(ancestor);
        return a == Root || Comparer.Equals(p, a) || p.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsMirror(string path)
    {
        var segments = Segments(path);
        return segments.Length > 0 && Comparer.Equals(segments[0], MirrorFolder);
    }

    /// <summary>Remplace les caractères interdits par Windows (noms de discussions, de fichiers Telegram).</summary>
    public static string SafeName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return cleaned.Length == 0 ? "_" : cleaned.Length > 120 ? cleaned[..120] : cleaned;
    }
}
