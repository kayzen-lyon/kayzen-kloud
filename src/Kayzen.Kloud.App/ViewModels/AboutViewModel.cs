// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Diagnostics;
using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using Kayzen.Kloud.App.Services;

namespace Kayzen.Kloud.App.ViewModels;

/// <summary>À propos : version, données locales, confidentialité et licences.</summary>
public sealed partial class AboutViewModel(KloudPaths paths) : ViewModelBase
{
    public string Version { get; } =
        typeof(AboutViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "inconnue";

    public string DataFolder => paths.Root;

    [RelayCommand]
    private void OpenDataFolder() => Open(paths.Root);

    [RelayCommand]
    private void OpenLog()
    {
        if (File.Exists(paths.Log))
        {
            Open(paths.Log);
        }
    }

    [RelayCommand]
    private static void OpenWebsite() => Open("https://kayzen-lyon.com");

    private static void Open(string target) =>
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
}
