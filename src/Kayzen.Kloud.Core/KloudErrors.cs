// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

namespace Kayzen.Kloud.Core;

public enum KloudError
{
    NotFound,
    PathNotFound,
    AlreadyExists,
    AccessDenied,
    NotEmpty,
    DiskFull,
    InvalidName,
    Busy,
    Offline,
}

/// <summary>Erreur de système de fichiers, traduite par le lecteur en code Windows.</summary>
public sealed class KloudException : Exception
{
    public KloudException()
    {
    }

    public KloudException(string message)
        : base(message)
    {
    }

    public KloudException(string message, Exception inner)
        : base(message, inner)
    {
    }

    public KloudException(KloudError error, string message)
        : base(message) => Error = error;

    public KloudError Error { get; }
}

/// <summary>Journal local (fichier dans le dossier de l'application) : rien n'est envoyé.</summary>
public static class KloudLog
{
    public static Action<string, Exception?>? Sink { get; set; }

    public static void Info(string message) => Sink?.Invoke(message, null);

    public static void Error(string message, Exception? exception = null) => Sink?.Invoke(message, exception);
}

/// <summary>Fenêtre en lecture seule sur une partie d'un flux (un morceau d'un gros fichier à envoyer).</summary>
public sealed class SubStream : Stream
{
    private readonly Stream _inner;
    private readonly long _start;
    private readonly long _length;
    private long _position;

    public SubStream(Stream inner, long start, long length)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
        _start = start;
        _length = length;
    }

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set => _position = Math.Clamp(value, 0, _length);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var remaining = _length - _position;
        if (remaining <= 0)
        {
            return 0;
        }

        _inner.Position = _start + _position;
        var read = _inner.Read(buffer[..(int)Math.Min(buffer.Length, remaining)]);
        _position += read;
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => _length + offset,
        };
        return _position;
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
