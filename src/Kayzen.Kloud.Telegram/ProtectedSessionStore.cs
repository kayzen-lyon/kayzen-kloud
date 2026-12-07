// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Security.Cryptography;

namespace Kayzen.Kloud.Telegram;

/// <summary>
/// Session Telegram enregistrée chiffrée par Windows (DPAPI, compte utilisateur courant) :
/// le fichier copié sur un autre PC ou un autre compte est inutilisable.
/// </summary>
public sealed class ProtectedSessionStore : MemoryStream
{
    private static readonly byte[] Entropy = "Kayzen Kloud session v1"u8.ToArray();
    private readonly string _path;
    private bool _dirty;

    public ProtectedSessionStore(string path)
    {
        _path = path;
        if (!File.Exists(path))
        {
            return;
        }

        try
        {
            var clear = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            base.Write(clear, 0, clear.Length);
            Position = 0;
        }
        catch (CryptographicException)
        {
            // Session d'un autre compte Windows ou abîmée : une nouvelle connexion sera demandée.
            SetLength(0);
        }
    }

    public static bool Exists(string path) => File.Exists(path);

    public override void Write(byte[] buffer, int offset, int count)
    {
        base.Write(buffer, offset, count);
        _dirty = true;
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        base.Write(buffer);
        _dirty = true;
    }

    public override void SetLength(long value)
    {
        base.SetLength(value);
        _dirty = true;
        Flush();
    }

    public override void Flush()
    {
        if (!_dirty)
        {
            return;
        }

        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var protectedBytes = ProtectedData.Protect(ToArray(), Entropy, DataProtectionScope.CurrentUser);
        var temp = _path + ".tmp";
        File.WriteAllBytes(temp, protectedBytes);
        File.Move(temp, _path, overwrite: true);
        _dirty = false;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _dirty && Length > 0)
        {
            Flush();
        }

        base.Dispose(disposing);
    }
}
