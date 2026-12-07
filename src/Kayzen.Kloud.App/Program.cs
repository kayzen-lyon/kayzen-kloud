// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using Avalonia;
using Avalonia.Media;

namespace Kayzen.Kloud.App;

internal static class Program
{
    public const string BodyFont = "avares://Kayzen Kloud/Assets/Fonts#Plus Jakarta Sans";
    private const string MutexName = @"Local\KayzenKloud";
    private const string ShowEventName = @"Local\KayzenKloud.Afficher";

    /// <summary>Lancé avec Windows : l'application démarre dans la zone de notification, sans fenêtre.</summary>
    public static bool StartHidden { get; private set; }

    /// <summary>Signalé par une seconde instance qui demande d'afficher la fenêtre existante.</summary>
    public static EventWaitHandle? ShowRequest { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // Une seule instance : le lecteur ne peut être monté qu'une fois.
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var first);
        if (!first)
        {
            if (EventWaitHandle.TryOpenExisting(ShowEventName, out var show))
            {
                show.Set();
                show.Dispose();
            }

            return 0;
        }

        using var showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        ShowRequest = showRequest;
        StartHidden = args.Contains(Services.StartupRegistration.Argument, StringComparer.OrdinalIgnoreCase);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }

    /// <summary>Utilisé aussi par l'aperçu du concepteur.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new FontManagerOptions { DefaultFamilyName = BodyFont })
            .LogToTrace();
}
