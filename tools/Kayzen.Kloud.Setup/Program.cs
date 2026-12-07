// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Kayzen.Kloud.Setup;

/// <summary>
/// Installateur de Kayzen Kloud pour l'utilisateur courant : aucun droit administrateur, aucune connexion réseau.
/// Usage : « Kayzen Kloud Setup.exe » (avec questions), « /silencieux » (entreprise),
/// « --desinstaller » (appelé par Windows), « --dossier &lt;chemin&gt; » + « --sans-integration » (tests).
/// </summary>
internal static partial class Program
{
    private const string Title = "Installation de Kayzen Kloud";
    private const string ExeName = "Kayzen Kloud.exe";
    private const string SetupName = "Kayzen Kloud Setup.exe";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\KayzenKloud";

    private static string Version => typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    [STAThread]
    private static int Main(string[] args)
    {
        var silent = args.Contains("/silencieux", StringComparer.OrdinalIgnoreCase);
        var integrate = !args.Contains("--sans-integration", StringComparer.OrdinalIgnoreCase);
        var folderIndex = Array.FindIndex(args, a => a.Equals("--dossier", StringComparison.OrdinalIgnoreCase));
        var target = folderIndex >= 0 && folderIndex + 1 < args.Length
            ? Path.GetFullPath(args[folderIndex + 1])
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Kayzen Kloud");

        try
        {
            return args.Contains("--desinstaller", StringComparer.OrdinalIgnoreCase)
                ? Uninstall(target, silent, integrate)
                : Install(target, silent, integrate);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (!silent) { Ask("L'opération a échoué : " + ex.Message, error: true); }
            return 1;
        }
    }

    private static int Install(string target, bool silent, bool integrate)
    {
        using var payload = typeof(Program).Assembly.GetManifestResourceStream("payload.zip");
        if (payload is null)
        {
            if (!silent) { Ask("Cet installateur est incomplet (programme absent).", error: true); }
            return 2;
        }

        if (!silent && !Ask($"Installer Kayzen Kloud {Version} pour votre compte ?\n\nDossier : {target}\n\n" +
                            "Sans publicité, sans traçage, sans droits administrateur.\n" +
                            "Le pilote Dokany, nécessaire au lecteur, pourra être installé ensuite depuis l'application."))
        {
            return 3;
        }

        if (Process.GetProcessesByName("Kayzen Kloud").Length > 0)
        {
            if (!silent) { Ask("Kayzen Kloud est ouvert : quittez-le (icône près de l'horloge › Quitter) puis relancez l'installation.", error: true); }
            return 4;
        }

        // Remplacement propre de la version précédente (les données sont ailleurs : %LocalAppData%\Kayzen\Kloud).
        if (Directory.Exists(target))
        {
            Directory.Delete(target, recursive: true);
        }

        Directory.CreateDirectory(target);
        using (var archive = new ZipArchive(payload, ZipArchiveMode.Read))
        {
            archive.ExtractToDirectory(target, overwriteFiles: true);
        }

        File.Copy(Environment.ProcessPath!, Path.Combine(target, SetupName), overwrite: true);
        var exe = Path.Combine(target, ExeName);

        if (integrate)
        {
            CreateShortcut(exe);
            RegisterUninstall(target, exe);
        }

        if (!silent && Ask("Kayzen Kloud est installé. Le lancer maintenant ?"))
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
        }

        return 0;
    }

    private static int Uninstall(string target, bool silent, bool integrate)
    {
        if (!silent && !Ask("Désinstaller Kayzen Kloud ?"))
        {
            return 3;
        }

        // Le lecteur monté par l'application garde ses fichiers ouverts : elle doit être quittée d'abord.
        if (Process.GetProcessesByName("Kayzen Kloud").Length > 0)
        {
            if (!silent) { Ask("Kayzen Kloud est ouvert : quittez-le (icône près de l'horloge › Quitter) puis relancez la désinstallation.", error: true); }
            return 4;
        }

        if (integrate)
        {
            File.Delete(ShortcutPath);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
            // Lancement avec Windows, si l'utilisateur l'avait activé.
            using var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            run?.DeleteValue("Kayzen Kloud", throwOnMissingValue: false);
        }

        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kayzen", "Kloud");
        if (!silent && Directory.Exists(data) &&
            Ask("Supprimer aussi les données de ce PC (session Telegram, cache, réglages) ?\n\n" +
                "Vos fichiers restent dans votre compte Telegram. Les fichiers pas encore envoyés seront perdus."))
        {
            Directory.Delete(data, recursive: true);
        }

        // L'installateur tourne depuis le dossier à supprimer : suppression différée par Windows après sa fermeture.
        var running = string.Equals(Path.GetDirectoryName(Environment.ProcessPath), target, StringComparison.OrdinalIgnoreCase);
        if (running)
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{target}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
            });
        }
        else if (Directory.Exists(target))
        {
            Directory.Delete(target, recursive: true);
        }

        if (!silent) { Ask("Kayzen Kloud a été désinstallé.", info: true); }
        return 0;
    }

    private static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Kayzen Kloud.lnk");

    /// <summary>Raccourci du menu Démarrer, via le composant Windows Script Host fourni avec Windows.</summary>
    private static void CreateShortcut(string exe)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new IOException("Création du raccourci impossible.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(ShortcutPath);
            link.TargetPath = exe;
            link.WorkingDirectory = Path.GetDirectoryName(exe);
            link.IconLocation = exe + ",0";
            link.Description = "Kayzen Kloud — votre Telegram comme un disque";
            link.Save();
            Marshal.FinalReleaseComObject(link);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    /// <summary>Entrée « Applications installées » de Windows, pour l'utilisateur courant.</summary>
    private static void RegisterUninstall(string target, string exe)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Kayzen Kloud");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "Kayzen");
        key.SetValue("URLInfoAbout", "https://www.kayzen-lyon.com");
        key.SetValue("DisplayIcon", exe);
        key.SetValue("InstallLocation", target);
        key.SetValue("UninstallString", $"\"{Path.Combine(target, SetupName)}\" --desinstaller");
        key.SetValue("QuietUninstallString", $"\"{Path.Combine(target, SetupName)}\" --desinstaller /silencieux");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        var size = new DirectoryInfo(target).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024;
        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, size), RegistryValueKind.DWord);
    }

    private static bool Ask(string text, bool error = false, bool info = false)
    {
        const uint YesNo = 0x4, Ok = 0x0, IconQuestion = 0x20, IconError = 0x10, IconInfo = 0x40;
        var type = error ? Ok | IconError : info ? Ok | IconInfo : YesNo | IconQuestion;
        return MessageBoxW(0, text, Title, type) == 6; // IDYES
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(nint window, string text, string caption, uint type);
}
