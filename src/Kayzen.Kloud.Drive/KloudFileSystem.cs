// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Security.AccessControl;
using DokanNet;
using Kayzen.Kloud.Core;
using FileAccess = DokanNet.FileAccess;

namespace Kayzen.Kloud.Drive;

/// <summary>
/// Traduit les appels du pilote Dokan (ce que fait l'Explorateur sur le lecteur) en opérations du moteur Kayzen Kloud.
/// </summary>
internal sealed class KloudFileSystem(KloudEngine engine) : IDokanOperations
{
    /// <summary>Capacité affichée par Windows : 1 Po.</summary>
    public const long DisplayedCapacity = 1L << 50;

    private const FileAccess WriteAccess = FileAccess.WriteData | FileAccess.AppendData | FileAccess.GenericWrite | FileAccess.GenericAll;

    public event Action? MountedChanged;

    private sealed class Handle
    {
        public bool CanWrite { get; init; }

        public WriteHandle? Writer { get; set; }
    }

    public NtStatus CreateFile(string fileName, FileAccess access, FileShare share, FileMode mode, FileOptions options, FileAttributes attributes, IDokanFileInfo info) =>
        Guard(fileName, () =>
        {
            var path = KloudPath.Normalize(fileName);
            var entry = engine.Get(path);

            if (info.IsDirectory)
            {
                switch (mode)
                {
                    case FileMode.CreateNew:
                        if (entry is not null)
                        {
                            return entry.IsDirectory ? DokanResult.AlreadyExists : DokanResult.FileExists;
                        }

                        engine.CreateDirectory(path);
                        return DokanResult.Success;
                    case FileMode.Open:
                        return entry is null ? DokanResult.PathNotFound : entry.IsDirectory ? DokanResult.Success : DokanResult.NotADirectory;
                    default:
                        return DokanResult.Success;
                }
            }

            // Ouverture d'un dossier sans l'indication « dossier » (cas courant de l'Explorateur).
            if (entry is { IsDirectory: true })
            {
                if (mode is FileMode.Open or FileMode.OpenOrCreate)
                {
                    info.IsDirectory = true;
                    return DokanResult.Success;
                }

                return mode == FileMode.CreateNew ? DokanResult.FileExists : DokanResult.AccessDenied;
            }

            var wantsWrite = (access & WriteAccess) != 0;
            var readOnly = entry?.IsReadOnly ?? KloudPath.IsMirror(path);
            if (readOnly && (wantsWrite || mode is FileMode.CreateNew or FileMode.Create or FileMode.Truncate || (entry is null && mode != FileMode.Open)))
            {
                return DokanResult.AccessDenied;
            }

            var handle = new Handle { CanWrite = wantsWrite || mode != FileMode.Open };
            info.Context = handle;

            switch (mode)
            {
                case FileMode.Open:
                    return entry is null ? NotFound(path) : DokanResult.Success;
                case FileMode.CreateNew:
                    if (entry is not null)
                    {
                        return DokanResult.FileExists;
                    }

                    handle.Writer = engine.OpenWrite(path, truncate: true);
                    return DokanResult.Success;
                case FileMode.Create:
                    handle.Writer = engine.OpenWrite(path, truncate: true);
                    return entry is null ? DokanResult.Success : DokanResult.AlreadyExists;
                case FileMode.Truncate:
                    if (entry is null)
                    {
                        return DokanResult.FileNotFound;
                    }

                    handle.Writer = engine.OpenWrite(path, truncate: true);
                    return DokanResult.Success;
                default: // OpenOrCreate, Append
                    if (entry is null)
                    {
                        handle.Writer = engine.OpenWrite(path, truncate: true);
                        return DokanResult.Success;
                    }

                    return DokanResult.AlreadyExists;
            }
        });

    public void Cleanup(string fileName, IDokanFileInfo info)
    {
        Guard(fileName, () =>
        {
            CloseWriter(info);
            if (info.DeletePending)
            {
                if (info.IsDirectory)
                {
                    engine.DeleteDirectory(fileName);
                }
                else
                {
                    engine.DeleteFile(fileName);
                }
            }

            return DokanResult.Success;
        });
    }

    public void CloseFile(string fileName, IDokanFileInfo info)
    {
        Guard(fileName, () =>
        {
            CloseWriter(info);
            info.Context = null;
            return DokanResult.Success;
        });
    }

    public NtStatus ReadFile(string fileName, byte[] buffer, out int bytesRead, long offset, IDokanFileInfo info)
    {
        var read = 0;
        var status = Guard(fileName, () =>
        {
            read = engine.Read(fileName, offset, buffer);
            return DokanResult.Success;
        });
        bytesRead = read;
        return status;
    }

    public NtStatus WriteFile(string fileName, byte[] buffer, out int bytesWritten, long offset, IDokanFileInfo info)
    {
        var written = 0;
        var status = Guard(fileName, () =>
        {
            var writer = Writer(fileName, info, truncate: false);
            if (writer is null)
            {
                return DokanResult.AccessDenied;
            }

            var length = writer.Length;
            var position = info.WriteToEndOfFile ? length : offset;
            var count = buffer.Length;

            // Une écriture « paging » (cache de Windows) ne doit jamais agrandir le fichier.
            if (info.PagingIo)
            {
                if (position >= length)
                {
                    return DokanResult.Success;
                }

                count = (int)Math.Min(count, length - position);
            }

            engine.Write(writer, position, buffer.AsSpan(0, count));
            written = count;
            return DokanResult.Success;
        });
        bytesWritten = written;
        return status;
    }

    public NtStatus FlushFileBuffers(string fileName, IDokanFileInfo info) => DokanResult.Success;

    public NtStatus GetFileInformation(string fileName, out FileInformation fileInfo, IDokanFileInfo info)
    {
        var entry = engine.Get(fileName);
        if (entry is null)
        {
            fileInfo = default;
            return NotFound(fileName);
        }

        fileInfo = ToInformation(entry);
        return DokanResult.Success;
    }

    public NtStatus FindFiles(string fileName, out IList<FileInformation> files, IDokanFileInfo info)
    {
        IList<FileInformation> found = [];
        var status = Guard(fileName, () =>
        {
            found = engine.List(fileName).Select(ToInformation).ToList();
            return DokanResult.Success;
        });
        files = found;
        return status;
    }

    public NtStatus FindFilesWithPattern(string fileName, string searchPattern, out IList<FileInformation> files, IDokanFileInfo info)
    {
        // Dokan filtre lui-même le résultat de FindFiles.
        files = [];
        return DokanResult.NotImplemented;
    }

    public NtStatus SetFileAttributes(string fileName, FileAttributes attributes, IDokanFileInfo info) => DokanResult.Success;

    public NtStatus SetFileTime(string fileName, DateTime? creationTime, DateTime? lastAccessTime, DateTime? lastWriteTime, IDokanFileInfo info) =>
        Guard(fileName, () =>
        {
            engine.SetTimes(fileName, creationTime, lastWriteTime);
            return DokanResult.Success;
        });

    /// <summary>Vérifie qu'un fichier peut être supprimé ; la suppression a lieu à sa fermeture.</summary>
    public NtStatus DeleteFile(string fileName, IDokanFileInfo info)
    {
        var entry = engine.Get(fileName);
        return entry switch
        {
            null => DokanResult.FileNotFound,
            { IsDirectory: true } => DokanResult.AccessDenied,
            { IsReadOnly: true } => DokanResult.AccessDenied,
            _ => DokanResult.Success,
        };
    }

    public NtStatus DeleteDirectory(string fileName, IDokanFileInfo info)
    {
        var entry = engine.Get(fileName);
        return entry switch
        {
            null => DokanResult.PathNotFound,
            { IsDirectory: false } => DokanResult.AccessDenied,
            { IsReadOnly: true } => DokanResult.AccessDenied,
            _ when entry.Path == KloudPath.Root => DokanResult.AccessDenied,
            _ => engine.CanDeleteDirectory(fileName) ? DokanResult.Success : DokanResult.DirectoryNotEmpty,
        };
    }

    public NtStatus MoveFile(string oldName, string newName, bool replace, IDokanFileInfo info) =>
        Guard(oldName, () =>
        {
            engine.Move(oldName, newName, replace);
            return DokanResult.Success;
        });

    public NtStatus SetEndOfFile(string fileName, long length, IDokanFileInfo info) =>
        Guard(fileName, () =>
        {
            var writer = Writer(fileName, info, truncate: length == 0);
            if (writer is null)
            {
                return DokanResult.AccessDenied;
            }

            engine.SetLength(writer, length);
            return DokanResult.Success;
        });

    public NtStatus SetAllocationSize(string fileName, long length, IDokanFileInfo info) =>
        Guard(fileName, () =>
        {
            if (info.Context is Handle { Writer: { } writer } && length < writer.Length)
            {
                engine.SetLength(writer, length);
            }

            return DokanResult.Success;
        });

    public NtStatus LockFile(string fileName, long offset, long length, IDokanFileInfo info) => DokanResult.Success;

    public NtStatus UnlockFile(string fileName, long offset, long length, IDokanFileInfo info) => DokanResult.Success;

    public NtStatus GetDiskFreeSpace(out long freeBytesAvailable, out long totalNumberOfBytes, out long totalNumberOfFreeBytes, IDokanFileInfo info)
    {
        totalNumberOfBytes = DisplayedCapacity;
        totalNumberOfFreeBytes = Math.Max(0, DisplayedCapacity - engine.Index.UsedBytes());
        freeBytesAvailable = totalNumberOfFreeBytes;
        return DokanResult.Success;
    }

    public NtStatus GetVolumeInformation(out string volumeLabel, out FileSystemFeatures features, out string fileSystemName, out uint maximumComponentLength, IDokanFileInfo info)
    {
        volumeLabel = "Kayzen Kloud";
        features = FileSystemFeatures.CasePreservedNames | FileSystemFeatures.UnicodeOnDisk;
        fileSystemName = "NTFS";
        maximumComponentLength = 255;
        return DokanResult.Success;
    }

    public NtStatus GetFileSecurity(string fileName, out FileSystemSecurity? security, AccessControlSections sections, IDokanFileInfo info)
    {
        security = null;
        return DokanResult.NotImplemented;
    }

    public NtStatus SetFileSecurity(string fileName, FileSystemSecurity security, AccessControlSections sections, IDokanFileInfo info) =>
        DokanResult.NotImplemented;

    public NtStatus Mounted(string mountPoint, IDokanFileInfo info)
    {
        MountedChanged?.Invoke();
        return DokanResult.Success;
    }

    public NtStatus Unmounted(IDokanFileInfo info)
    {
        MountedChanged?.Invoke();
        return DokanResult.Success;
    }

    public NtStatus FindStreams(string fileName, out IList<FileInformation> streams, IDokanFileInfo info)
    {
        streams = [];
        return DokanResult.NotImplemented;
    }

    // ----- Outils -------------------------------------------------------------------------------

    /// <summary>Le contenu n'est préparé pour l'écriture qu'à la première écriture réelle (évite des téléchargements inutiles).</summary>
    private WriteHandle? Writer(string fileName, IDokanFileInfo info, bool truncate)
    {
        if (info.Context is not Handle handle || !handle.CanWrite)
        {
            return null;
        }

        return handle.Writer ??= engine.OpenWrite(fileName, truncate);
    }

    private void CloseWriter(IDokanFileInfo info)
    {
        if (info.Context is Handle { Writer: { } writer } handle)
        {
            handle.Writer = null;
            engine.CloseWrite(writer);
        }
    }

    /// <summary>Windows distingue « fichier introuvable » et « dossier parent introuvable ».</summary>
    private NtStatus NotFound(string path) =>
        engine.Get(KloudPath.Parent(path)) is { IsDirectory: true } ? DokanResult.FileNotFound : DokanResult.PathNotFound;

    private static FileInformation ToInformation(Entry entry) => new()
    {
        FileName = entry.Name,
        Attributes = entry.IsDirectory
            ? FileAttributes.Directory | (entry.IsReadOnly ? FileAttributes.ReadOnly : 0)
            : (entry.IsReadOnly ? FileAttributes.ReadOnly : FileAttributes.Archive),
        CreationTime = entry.Created.ToLocalTime(),
        LastAccessTime = entry.Modified.ToLocalTime(),
        LastWriteTime = entry.Modified.ToLocalTime(),
        Length = entry.IsDirectory ? 0 : entry.Size,
    };

    private static NtStatus Guard(string path, Func<NtStatus> action)
    {
        try
        {
            return action();
        }
        catch (KloudException ex)
        {
            if (ex.Error is not (KloudError.NotFound or KloudError.PathNotFound or KloudError.AlreadyExists))
            {
                KloudLog.Error($"Lecteur : {ex.Error} sur {path}", ex);
            }

            return ex.Error switch
            {
                KloudError.NotFound => DokanResult.FileNotFound,
                KloudError.PathNotFound => DokanResult.PathNotFound,
                KloudError.AlreadyExists => DokanResult.FileExists,
                KloudError.AccessDenied => DokanResult.AccessDenied,
                KloudError.NotEmpty => DokanResult.DirectoryNotEmpty,
                KloudError.DiskFull => DokanResult.DiskFull,
                KloudError.InvalidName => DokanResult.InvalidName,
                KloudError.Busy => DokanResult.SharingViolation,
                _ => DokanResult.Error,
            };
        }
#pragma warning disable CA1031 // Une exception non gérée ferait planter le pilote : toute erreur devient un code Windows.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            KloudLog.Error("Lecteur : erreur sur " + path, ex);
            return ex is IOException or UnauthorizedAccessException ? DokanResult.Error : DokanResult.InternalError;
        }
    }
}
