// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Styling;
using Kayzen.Kloud.Core;
using Microsoft.Win32;

namespace Kayzen.Kloud.App.Services;

/// <summary>Dossiers locaux de Kayzen Kloud (%LocalAppData%\Kayzen\Kloud).</summary>
public sealed class KloudPaths
{
    public KloudPaths(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kayzen", "Kloud");
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Session => Path.Combine(Root, "session.dat");

    public string Database => Path.Combine(Root, "index.db");

    public string Cache => Path.Combine(Root, "cache");

    /// <summary>Fichiers en attente d'envoi à Telegram.</summary>
    public string Staging => Path.Combine(Root, "envois");

    public string Settings => Path.Combine(Root, "reglages.json");

    public string Log => Path.Combine(Root, "journal.log");
}

public enum AppTheme
{
    System,
    Light,
    Dark,
}

/// <summary>Discussion Telegram synchronisée dans le dossier « Telegram » du lecteur.</summary>
public sealed record MirrorChatSetting(long Id, string Title);

/// <summary>Réglages de l'utilisateur, enregistrés localement (jamais envoyés).</summary>
public sealed record AppSettings
{
    public string DriveLetter { get; init; } = "T";

    public bool MountAtStartup { get; init; } = true;

    public bool StartWithWindows { get; init; }

    /// <summary>Taille maximale du cache local, en Go.</summary>
    public int CacheMaxGb { get; init; } = 10;

    public bool Preload { get; init; } = true;

    public bool AutoSync { get; init; } = true;

    public int SyncIntervalMinutes { get; init; } = 15;

    public IReadOnlyList<MirrorChatSetting> MirrorChats { get; init; } = [];

    public AppTheme Theme { get; init; } = AppTheme.Dark;
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

public sealed class SettingsStore(string path)
{
    private AppSettings? _current;

    public event Action<AppSettings>? Saved;

    public AppSettings Current => _current ??= Load();

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings), Encoding.UTF8);
        File.Move(temp, path, overwrite: true);
        _current = settings;
        Saved?.Invoke(settings);
    }

    private AppSettings Load()
    {
        if (!File.Exists(path))
        {
            return new AppSettings();
        }

        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
        }
        catch (JsonException)
        {
            return new AppSettings(); // Fichier abîmé : réglages par défaut plutôt qu'un blocage.
        }
    }
}

/// <summary>Lancement avec Windows (clé « Run » de l'utilisateur, sans droits administrateur).</summary>
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Kayzen Kloud";
    public const string Argument = "--demarrage";

    public static void Apply(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled && Environment.ProcessPath is { } exe)
        {
            key.SetValue(ValueName, $"\"{exe}\" {Argument}");
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}

/// <summary>Journal local, plafonné à 5 Mo (l'ancien est gardé sous journal.old.log).</summary>
public static class FileLog
{
    private static readonly Lock Gate = new();

    public static void Attach(string path)
    {
        KloudLog.Sink = (message, exception) =>
        {
            var line = string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}")
                       + (exception is null ? string.Empty : " — " + exception.GetType().Name + " : " + exception.Message);
            lock (Gate)
            {
                try
                {
                    if (File.Exists(path) && new FileInfo(path).Length > 5_000_000)
                    {
                        File.Move(path, Path.ChangeExtension(path, ".old.log"), overwrite: true);
                    }

                    File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
                }
                catch (IOException)
                {
                    // Le journal est facultatif.
                }
            }
        };
    }
}

public static class ThemeSwitcher
{
    public static void Apply(AppTheme theme)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = theme switch
            {
                AppTheme.Light => ThemeVariant.Light,
                AppTheme.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
        }
    }
}

/// <summary>Tailles lisibles en français (1,5 Go).</summary>
public static class Format
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    public static string Size(long bytes)
    {
        string[] units = ["octets", "Ko", "Mo", "Go", "To", "Po"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? bytes.ToString("N0", French) + " octets" : value.ToString(value < 10 ? "0.#" : "0", French) + " " + units[unit];
    }

    public static string Number(int value) => value.ToString("N0", French);

    public static string When(DateTime? utc) => utc is { } date
        ? date.ToLocalTime().ToString("dddd d MMMM à HH:mm", French)
        : "jamais";
}
