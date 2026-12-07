// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kayzen.Kloud.App.Services;
using Kayzen.Kloud.Core;
using Kayzen.Kloud.Drive;

namespace Kayzen.Kloud.App.ViewModels;

public sealed record ThemeChoice(AppTheme Value, string Label);

public sealed record CacheChoice(int Gb, string Label);

/// <summary>Réglages : lettre du lecteur, démarrage, cache local, apparence et déconnexion.</summary>
public sealed partial class SettingsViewModel(KloudHost host, SettingsStore settings, Action onLoggedOut) : ViewModelBase
{
    public IReadOnlyList<ThemeChoice> Themes { get; } =
    [
        new(AppTheme.Dark, "Sombre"),
        new(AppTheme.Light, "Clair"),
        new(AppTheme.System, "Comme Windows"),
    ];

    public IReadOnlyList<CacheChoice> CacheSizes { get; } =
        [.. new[] { 2, 5, 10, 20, 50, 100 }.Select(gb => new CacheChoice(gb, gb + " Go"))];

    [ObservableProperty]
    public partial IReadOnlyList<string> Letters { get; set; } = [];

    [ObservableProperty]
    public partial string? DriveLetter { get; set; }

    [ObservableProperty]
    public partial bool MountAtStartup { get; set; }

    [ObservableProperty]
    public partial bool StartWithWindows { get; set; }

    [ObservableProperty]
    public partial CacheChoice? CacheSize { get; set; }

    [ObservableProperty]
    public partial bool Preload { get; set; }

    [ObservableProperty]
    public partial ThemeChoice? Theme { get; set; }

    [ObservableProperty]
    public partial string CacheUsage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? Message { get; set; }

    /// <summary>Deuxième clic nécessaire pour se déconnecter.</summary>
    [ObservableProperty]
    public partial bool IsConfirmingLogout { get; set; }

    [ObservableProperty]
    public partial string LogoutWarning { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    public string DataFolder => host.Paths.Root;

    public void Load()
    {
        var current = settings.Current;
        var letters = DriveHost.FreeLetters().Select(c => c.ToString()).ToList();
        if (host.Drive.MountedLetter is { } mounted && !letters.Contains(mounted.ToString()))
        {
            letters.Add(mounted.ToString());
        }

        letters.Sort(StringComparer.Ordinal);
        Letters = letters;
        DriveLetter = letters.Contains(current.DriveLetter) ? current.DriveLetter : letters.FirstOrDefault();
        MountAtStartup = current.MountAtStartup;
        StartWithWindows = current.StartWithWindows;
        CacheSize = CacheSizes.FirstOrDefault(c => c.Gb == current.CacheMaxGb) ?? CacheSizes[2];
        Preload = current.Preload;
        Theme = Themes.FirstOrDefault(t => t.Value == current.Theme) ?? Themes[0];
        Message = null;
        IsConfirmingLogout = false;
        RefreshCacheUsage();
    }

    private void RefreshCacheUsage() =>
        CacheUsage = host.Cache is { } cache ? Format.Size(cache.SizeBytes) + " utilisés" : string.Empty;

    [RelayCommand]
    private async Task SaveAsync()
    {
        var previous = settings.Current;
        var letter = DriveLetter ?? previous.DriveLetter;
        try
        {
            settings.Save(previous with
            {
                DriveLetter = letter,
                MountAtStartup = MountAtStartup,
                StartWithWindows = StartWithWindows,
                CacheMaxGb = CacheSize?.Gb ?? previous.CacheMaxGb,
                Preload = Preload,
                Theme = Theme?.Value ?? previous.Theme,
            });
        }
        catch (IOException ex)
        {
            Message = "Les réglages n'ont pas pu être enregistrés : " + ex.Message;
            return;
        }

        ThemeSwitcher.Apply(Theme?.Value ?? previous.Theme);

        // Nouvelle lettre : le lecteur est remonté tout de suite.
        if (host.Drive.IsMounted && host.Drive.MountedLetter?.ToString() != letter)
        {
            IsBusy = true;
            await Task.Run(() =>
            {
                host.Unmount();
                host.TryMount();
            });
            IsBusy = false;
        }

        Message = "Réglages enregistrés.";
    }

    [RelayCommand]
    private async Task ClearCacheAsync()
    {
        if (host.Cache is not { } cache)
        {
            return;
        }

        IsBusy = true;
        await Task.Run(cache.Clear);
        IsBusy = false;
        RefreshCacheUsage();
        Message = "Cache vidé. Les fichiers seront retéléchargés depuis Telegram à la prochaine ouverture.";
    }

    [RelayCommand]
    private void AskLogout()
    {
        var pending = host.PendingOperations;
        LogoutWarning = pending > 0
            ? $"{Format.Number(pending)} opération(s) ne sont pas encore envoyées à Telegram : elles seront perdues. Le lecteur sera démonté et le cache de ce PC effacé."
            : "Le lecteur sera démonté et le cache de ce PC effacé. Vos fichiers restent dans Telegram.";
        IsConfirmingLogout = true;
    }

    [RelayCommand]
    private void CancelLogout() => IsConfirmingLogout = false;

    [RelayCommand]
    private async Task LogoutAsync()
    {
        IsBusy = true;
        try
        {
            await Task.Run(host.LogoutAsync);
        }
#pragma warning disable CA1031 // La session locale est effacée même si Telegram ne répond pas.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            KloudLog.Error("Déconnexion", ex);
        }
        finally
        {
            IsBusy = false;
            IsConfirmingLogout = false;
        }

        onLoggedOut();
    }
}
