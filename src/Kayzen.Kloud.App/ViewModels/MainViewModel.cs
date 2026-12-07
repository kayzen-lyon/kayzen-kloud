// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kayzen.Kloud.App.Services;
using Kayzen.Kloud.Core;

namespace Kayzen.Kloud.App.ViewModels;

public abstract class ViewModelBase : ObservableObject;

/// <summary>Fenêtre principale : écran de connexion, puis navigation Accueil / Synchronisation / Réglages / À propos.</summary>
public sealed partial class MainViewModel : ViewModelBase
{
    private readonly KloudHost _host;
    private readonly DispatcherTimer _refresh;

    public MainViewModel(KloudHost host, SettingsStore settings)
    {
        _host = host;
        Login = new LoginViewModel(host, OnLoggedInAsync);
        Home = new HomeViewModel(host, ShowSync);
        Sync = new SyncViewModel(host, settings);
        Settings = new SettingsViewModel(host, settings, OnLoggedOut);
        About = new AboutViewModel(host.Paths);
        Current = Home;

        // Les événements du moteur arrivent sur des fils de travail : l'écran est rafraîchi au plus 2 fois par seconde.
        _refresh = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => RefreshIfDirty());
        host.StateChanged += MarkDirty;
        host.TransferChanged += _ => MarkDirty();
        host.Notice += message => Dispatcher.UIThread.Post(() => Notice = message);
        _refresh.Start();
    }

    private volatile bool _dirty = true;

    public LoginViewModel Login { get; }

    public HomeViewModel Home { get; }

    public SyncViewModel Sync { get; }

    public SettingsViewModel Settings { get; }

    public AboutViewModel About { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLogin))]
    public partial bool IsLoggedIn { get; set; }

    /// <summary>Reprise de la session au lancement (écran d'attente).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLogin))]
    public partial bool IsStarting { get; set; } = true;

    public bool ShowLogin => !IsStarting && !IsLoggedIn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string? Notice { get; set; }

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHomeActive), nameof(IsSyncActive), nameof(IsSettingsActive), nameof(IsAboutActive))]
    public partial ViewModelBase Current { get; set; }

    public bool IsHomeActive => Current == Home;

    public bool IsSyncActive => Current == Sync;

    public bool IsSettingsActive => Current == Settings;

    public bool IsAboutActive => Current == About;

    public async Task StartAsync()
    {
        try
        {
            IsLoggedIn = await Task.Run(_host.ResumeAsync);
        }
#pragma warning disable CA1031 // Pas de réseau au démarrage : on propose de se reconnecter au lieu de fermer l'application.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            KloudLog.Error("Reprise de la session", ex);
            Notice = "Connexion à Telegram impossible pour le moment : " + ex.Message;
        }

        IsStarting = false;
        if (!IsLoggedIn)
        {
            Login.Begin();
        }

        MarkDirty();
    }

    public Task SyncNowAsync() => _host.SyncNowAsync();

    [RelayCommand]
    private void ShowHome() => Current = Home;

    [RelayCommand]
    private void ShowSync()
    {
        Current = Sync;
        Sync.Refresh();
    }

    [RelayCommand]
    private void ShowSettings()
    {
        Settings.Load();
        Current = Settings;
    }

    [RelayCommand]
    private void ShowAbout() => Current = About;

    [RelayCommand]
    private void DismissNotice() => Notice = null;

    private async Task OnLoggedInAsync()
    {
        await Task.Run(_host.StartAsync);
        IsLoggedIn = true;
        Current = Home;
        MarkDirty();
    }

    private void OnLoggedOut()
    {
        IsLoggedIn = false;
        Current = Home;
        Login.Begin();
    }

    private void MarkDirty() => _dirty = true;

    private void RefreshIfDirty()
    {
        if (!_dirty)
        {
            return;
        }

        _dirty = false;
        Home.Refresh();
        if (Current == Sync)
        {
            Sync.RefreshStatus();
        }
    }
}
