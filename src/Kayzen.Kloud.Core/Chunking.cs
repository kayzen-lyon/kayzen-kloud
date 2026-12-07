// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

namespace Kayzen.Kloud.Core;

/// <summary>
/// Découpage des fichiers : Telegram limite chaque fichier à 2 Go (4 Go avec Premium). Kayzen Kloud envoie
/// des morceaux de 1 Gio, ce qui limite aussi ce qu'il faut renvoyer quand une connexion coupe.
/// </summary>
public static class Chunking
{
    public const long PartSize = 1L << 30;

    /// <summary>Taille des blocs lus sur Telegram et gardés en cache (imposée par l'API : 1 Mio au plus, aligné).</summary>
    public const int BlockSize = 1 << 20;

    public static IReadOnlyList<(int Index, long Offset, long Length)> Plan(long size, long partSize = PartSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(partSize);

        // Un fichier vide occupe quand même un message, pour exister sur les autres PC.
        if (size == 0)
        {
            return [(0, 0, 0)];
        }

        var parts = new List<(int, long, long)>();
        for (long offset = 0, index = 0; offset < size; offset += partSize, index++)
        {
            parts.Add(((int)index, offset, Math.Min(partSize, size - offset)));
        }

        return parts;
    }

    /// <summary>Morceau qui contient la position demandée, ou null au-delà de la fin du fichier.</summary>
    public static Part? Locate(IReadOnlyList<Part> parts, long offset)
    {
        ArgumentNullException.ThrowIfNull(parts);
        foreach (var part in parts)
        {
            if (offset >= part.Offset && offset < part.Offset + part.Length)
            {
                return part;
            }
        }

        return null;
    }
}
