// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Diagnostics;
using System.Security.Cryptography;
using DokanNet;
using DokanNet.Logging;
using Kayzen.Kloud.Core;

namespace Kayzen.Kloud.Drive;

/// <summary>Montage et démontage du lecteur virtuel (lettre au choix de l'utilisateur).</summary>
public sealed class DriveHost : IDisposable
{
    private Dokan? _dokan;
    private DokanInstance? _instance;

    public char? MountedLetter { get; private set; }

    public bool IsMounted => _instance is { IsDisposed: false } && MountedLetter is not null;

    public event Action? StateChanged;

    /// <summary>Le pilote Dokany est-il installé sur ce PC ?</summary>
    public static bool IsDriverInstalled() =>
        File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "dokan2.dll"));

    /// <summary>Lettres de lecteur libres, de D à Z.</summary>
    public static IReadOnlyList<char> FreeLetters()
    {
        var used = DriveInfo.GetDrives().Select(d => char.ToUpperInvariant(d.Name[0])).ToHashSet();
        return Enumerable.Range('D', 'Z' - 'D' + 1).Select(c => (char)c).Where(c => !used.Contains(c)).ToList();
    }

    public void Mount(char letter, KloudEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        Unmount();
        letter = char.ToUpperInvariant(letter);
        if (!FreeLetters().Contains(letter))
        {
            throw new InvalidOperationException($"La lettre {letter}: est déjà utilisée par un autre lecteur.");
        }

        var fileSystem = new KloudFileSystem(engine);
        fileSystem.MountedChanged += () => StateChanged?.Invoke();
        _dokan = new Dokan(new DokanLog());
        _instance = new DokanInstanceBuilder(_dokan)
            .ConfigureOptions(options =>
            {
                options.MountPoint = letter + @":\";
                options.Options = DokanOptions.CurrentSession;
                // Une lecture sur Telegram peut prendre quelques secondes : on laisse 2 minutes au lieu de 15 s.
                options.TimeOut = TimeSpan.FromMinutes(2);
            })
            .Build(fileSystem);
        MountedLetter = letter;
        KloudLog.Info($"Lecteur monté en {letter}:");
        StateChanged?.Invoke();
    }

    public void Unmount()
    {
        if (MountedLetter is { } letter && _dokan is not null)
        {
            _dokan.RemoveMountPoint(letter + @":\");
            KloudLog.Info($"Lecteur {letter}: démonté");
        }

        _instance?.Dispose();
        _instance = null;
        _dokan?.Dispose();
        _dokan = null;
        MountedLetter = null;
        StateChanged?.Invoke();
    }

    public void Dispose() => Unmount();
}

/// <summary>
/// Installation du pilote Dokany (gratuit, LGPL) livré avec Kayzen Kloud. Le paquet est vérifié par son empreinte
/// SHA-256 avant d'être lancé ; Windows demande l'accord de l'administrateur.
/// </summary>
public static class DokanSetup
{
    public const string PackageName = "Dokan_x64.msi";

    /// <summary>Empreinte publiée par Dokany pour la version 2.3.1.1000 (GitHub, dokan-dev/dokany).</summary>
    public const string PackageSha256 = "69ff8cb37bfec3a75921c85ffd1c6370b50a9ec4ecef2cf3a009d488dcbf5465";

    public static string PackagePath => Path.Combine(AppContext.BaseDirectory, PackageName);

    public static bool IsPackageAvailable => File.Exists(PackagePath);

    public static async Task<bool> InstallAsync()
    {
        if (!IsPackageAvailable)
        {
            throw new FileNotFoundException("Le paquet d'installation de Dokany est absent de Kayzen Kloud. Réinstallez l'application.");
        }

        await using (var stream = File.OpenRead(PackagePath))
        {
            var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream).ConfigureAwait(false));
            if (hash != PackageSha256)
            {
                throw new CryptographicException("Le paquet Dokany a été modifié : installation refusée.");
            }
        }

        using var process = Process.Start(new ProcessStartInfo("msiexec.exe", $"/i \"{PackagePath}\" /passive /norestart")
        {
            UseShellExecute = true,
            Verb = "runas",
        }) ?? throw new InvalidOperationException("Impossible de lancer l'installation de Dokany.");
        await process.WaitForExitAsync().ConfigureAwait(false);

        // 0 = réussi, 3010 = réussi mais redémarrage conseillé.
        KloudLog.Info("Installation de Dokany terminée, code " + process.ExitCode);
        return process.ExitCode is 0 or 3010 && IsDriverInstalledAfterSetup();
    }

    private static bool IsDriverInstalledAfterSetup() => DriveHost.IsDriverInstalled();
}
