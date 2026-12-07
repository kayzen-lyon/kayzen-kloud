// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using Kayzen.Kloud.App.Services;
using Kayzen.Kloud.App.ViewModels;
using Kayzen.Kloud.App.Views;
using Kayzen.Kloud.Core;

namespace Kayzen.Kloud.App;

// L'hôte est libéré à la sortie de l'application (événement Exit), pas par un Dispose de App.
#pragma warning disable CA1001
public sealed partial class App : Application
#pragma warning restore CA1001
{
    private MainWindow? _window;
    private KloudHost? _host;
    private bool _quitting;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = new KloudPaths();
            FileLog.Attach(paths.Log);
            KloudLog.Info("Démarrage de Kayzen Kloud");

            var settings = new SettingsStore(paths.Settings);
            ThemeSwitcher.Apply(settings.Current.Theme);
            _host = new KloudHost(paths, settings);
            var main = new MainViewModel(_host, settings);

            _window = new MainWindow { DataContext = main };
            _window.Closing += (_, e) =>
            {
                // Fermer la fenêtre ne coupe pas le lecteur : Kayzen Kloud reste dans la zone de notification.
                if (!_quitting)
                {
                    e.Cancel = true;
                    _window.Hide();
                }
            };

            CreateTrayIcon(main);
            if (!Program.StartHidden)
            {
                _window.Show();
            }

            ListenForShowRequests();
            _ = main.StartAsync();
            desktop.Exit += (_, _) => _host.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void CreateTrayIcon(MainViewModel main)
    {
        var menu = new NativeMenu();
        menu.Items.Add(Item("Ouvrir Kayzen Kloud", ShowWindow));
        menu.Items.Add(Item("Ouvrir le lecteur", () => _host?.OpenInExplorer()));
        menu.Items.Add(Item("Synchroniser maintenant", () => _ = main.SyncNowAsync()));
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(Item("Quitter", Quit));

        using var icon = AssetLoader.Open(new Uri("avares://Kayzen Kloud/Assets/Brand/kayzen-kloud.ico"));
        var tray = new TrayIcon
        {
            Icon = new WindowIcon(icon),
            ToolTipText = "Kayzen Kloud",
            Menu = menu,
        };
        tray.Clicked += (_, _) => ShowWindow();
        TrayIcon.SetIcons(this, [tray]);
    }

    private static NativeMenuItem Item(string header, Action action)
    {
        var item = new NativeMenuItem(header);
        item.Click += (_, _) => action();
        return item;
    }

    private void ShowWindow()
    {
        if (_window is null)
        {
            return;
        }

        _window.Show();
        _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void Quit()
    {
        _quitting = true;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    /// <summary>Une seconde instance lancée par l'utilisateur affiche simplement la fenêtre existante.</summary>
    private void ListenForShowRequests()
    {
        if (Program.ShowRequest is not { } request)
        {
            return;
        }

        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    request.WaitOne();
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                Dispatcher.UIThread.Post(ShowWindow);
            }
        })
        {
            IsBackground = true,
            Name = "Kayzen Kloud - instance unique",
        };
        thread.Start();
    }
}
