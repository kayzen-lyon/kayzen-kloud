// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Security.Cryptography;
using System.Text;

namespace Kayzen.Kloud.Core;

/// <summary>
/// Cache local des blocs déjà lus sur Telegram (1 Mio chacun), plafonné par l'utilisateur.
/// Les blocs les moins récemment utilisés sont effacés en premier. Le contenu reste sur le PC : rien n'est envoyé.
/// </summary>
public sealed class BlockCache
{
    private readonly string _root;
    private readonly Lock _gate = new();
    private long _size = -1;

    public BlockCache(string root, long maxBytes)
    {
        _root = root;
        MaxBytes = maxBytes;
        Directory.CreateDirectory(_root);
    }

    public long MaxBytes { get; set; }

    public long SizeBytes
    {
        get
        {
            lock (_gate)
            {
                if (_size < 0)
                {
                    _size = Files().Sum(f => f.Length);
                }

                return _size;
            }
        }
    }

    public bool TryRead(string key, long blockIndex, Span<byte> destination, out int count)
    {
        var path = PathOf(key, blockIndex);
        count = 0;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            count = stream.Read(destination);
            File.SetLastAccessTimeUtc(path, DateTime.UtcNow);
            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
        catch (IOException)
        {
            return false; // Bloc en cours d'écriture par un autre fil : on relira sur Telegram.
        }
    }

    public bool Contains(string key, long blockIndex) => File.Exists(PathOf(key, blockIndex));

    public void Write(string key, long blockIndex, ReadOnlySpan<byte> data)
    {
        if (MaxBytes <= 0)
        {
            return;
        }

        var path = PathOf(key, blockIndex);
        var temp = path + "." + Environment.CurrentManagedThreadId + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(data);
            }

            File.Move(temp, path, overwrite: true);
            lock (_gate)
            {
                if (_size >= 0)
                {
                    _size += data.Length;
                }
            }
        }
        catch (IOException)
        {
            TryDelete(temp); // Disque plein ou bloc déjà écrit : le cache est facultatif.
        }
        catch (UnauthorizedAccessException)
        {
            TryDelete(temp);
        }

        if (SizeBytes > MaxBytes)
        {
            Trim(MaxBytes * 9 / 10);
        }
    }

    /// <summary>Supprime les blocs les plus anciens jusqu'à repasser sous la taille visée.</summary>
    public void Trim(long targetBytes)
    {
        lock (_gate)
        {
            var files = Files().OrderBy(f => f.LastAccessTimeUtc).ToList();
            var total = files.Sum(f => f.Length);
            foreach (var file in files)
            {
                if (total <= targetBytes)
                {
                    break;
                }

                total -= file.Length;
                TryDelete(file.FullName);
            }

            _size = total;
        }
    }

    public void Clear() => Trim(0);

    /// <summary>Oublie les blocs d'un fichier supprimé ou remplacé.</summary>
    public void Forget(string key)
    {
        var directory = Path.Combine(_root, Hash(key));
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // Un bloc est en cours de lecture : il sera effacé par le nettoyage suivant.
        }
        catch (UnauthorizedAccessException)
        {
        }

        lock (_gate)
        {
            _size = -1;
        }
    }

    private IEnumerable<FileInfo> Files() =>
        new DirectoryInfo(_root).EnumerateFiles("*.blk", SearchOption.AllDirectories);

    private string PathOf(string key, long blockIndex) =>
        Path.Combine(_root, Hash(key), blockIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".blk");

    private static string Hash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24];

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
