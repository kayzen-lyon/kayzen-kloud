// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kayzen.Kloud.App.Services;
using Kayzen.Kloud.Core;
using Kayzen.Kloud.Drive;

namespace Kayzen.Kloud.App.ViewModels;

/// <summary>Accueil : état du lecteur, volume stocké, envoi en cours et dernière synchronisation.</summary>
public sealed partial class HomeViewModel(KloudHost host, Action showSync) : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsDriver))]
    public partial bool IsDriverInstalled { get; set; } = DriveHost.IsDriverInstalled();

    public bool NeedsDriver => !IsDriverInstalled;

    /// <summary>Le programme d'installation de Dokany est livré avec l'application.</summary>
    public bool CanInstallDriver { get; } = DokanSetup.IsPackageAvailable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotMounted))]
    public partial bool IsMounted { get; set; }

    public bool IsNotMounted => !IsMounted;

    [ObservableProperty]
    public partial string DriveTitle { get; set; } = "Lecteur non monté";

    [ObservableProperty]
    public partial string DriveDetail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string UsedText { get; set; } = "0 octets";

    [ObservableProperty]
    public partial string FilesText { get; set; } = "0";

    [ObservableProperty]
    public partial string FoldersText { get; set; } = "0";

    [ObservableProperty]
    public partial string CacheText { get; set; } = "0 octets";

    [ObservableProperty]
    public partial bool HasTransfer { get; set; }

    [ObservableProperty]
    public partial string TransferText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double TransferProgress { get; set; }

    [ObservableProperty]
    public partial string QueueText { get; set; } = "Aucun envoi en attente";

    [ObservableProperty]
    public partial string? TransferError { get; set; }

    [ObservableProperty]
    public partial string LastSyncText { get; set; } = "jamais";

    [ObservableProperty]
    public partial bool IsSyncing { get; set; }

    [ObservableProperty]
    public partial string AccountName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsInstalling { get; set; }

    public void Refresh()
    {
        IsDriverInstalled = DriveHost.IsDriverInstalled();
        IsMounted = host.Drive.IsMounted;
        DriveTitle = host.Drive.MountedLetter is { } letter ? $"Lecteur {letter}: monté" : "Lecteur non monté";
        DriveDetail = IsMounted
            ? "Vos fichiers sont visibles dans l'Explorateur, comme sur un disque."
            : IsDriverInstalled
                ? "Montez le lecteur pour retrouver vos fichiers dans l'Explorateur."
                : "Le pilote Dokany est nécessaire pour afficher le lecteur dans Windows.";

        if (host.Index is { } index)
        {
            var (files, folders) = index.Count();
            UsedText = Format.Size(index.UsedBytes());
            FilesText = Format.Number(files);
            FoldersText = Format.Number(folders);
        }

        CacheText = host.Cache is { } cache ? Format.Size(cache.SizeBytes) + " sur " + Format.Size(cache.MaxBytes) : "—";
        AccountName = host.Account?.DisplayName ?? string.Empty;
        IsSyncing = host.IsSyncing;
        LastSyncText = IsSyncing ? "en cours…" : Format.When(host.LastSync?.FinishedUtc);

        var transfer = host.LastTransfer;
        var queued = transfer?.Queued ?? host.PendingOperations;
        HasTransfer = transfer?.FileName is not null;
        TransferText = transfer?.FileName is { } name
            ? $"{name} — {Format.Size(transfer.Sent)} sur {Format.Size(transfer.Total)}"
            : string.Empty;
        TransferProgress = transfer is { Total: > 0 } t ? 100.0 * t.Sent / t.Total : 0;
        QueueText = queued switch
        {
            0 => "Aucun envoi en attente",
            1 => "1 opération en attente",
            _ => $"{Format.Number(queued)} opérations en attente",
        };
        TransferError = transfer?.LastError;
    }

    [RelayCommand]
    private async Task MountAsync()
    {
        await Task.Run(host.TryMount);
        Refresh();
    }

    [RelayCommand]
    private async Task UnmountAsync()
    {
        await Task.Run(host.Unmount);
        Refresh();
    }

    [RelayCommand]
    private void OpenDrive() => host.OpenInExplorer();

    [RelayCommand]
    private async Task SyncNowAsync()
    {
        IsSyncing = true;
        LastSyncText = "en cours…";
        await Task.Run(() => host.SyncNowAsync());
        Refresh();
    }

    [RelayCommand]
    private void ShowSync() => showSync();

    /// <summary>Installe Dokany (Windows demande l'autorisation administrateur), puis monte le lecteur.</summary>
    [RelayCommand]
    private async Task InstallDriverAsync()
    {
        IsInstalling = true;
        try
        {
            if (await DokanSetup.InstallAsync() && DriveHost.IsDriverInstalled())
            {
                await Task.Run(host.TryMount);
            }
        }
#pragma warning disable CA1031 // Installation refusée ou échouée : l'utilisateur garde la main.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            KloudLog.Error("Installation de Dokany", ex);
            DriveDetail = "L'installation du pilote n'a pas abouti : " + ex.Message;
            return;
        }
        finally
        {
            IsInstalling = false;
        }

        Refresh();
    }
}
