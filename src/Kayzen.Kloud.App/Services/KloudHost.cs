// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Diagnostics;
using System.Globalization;
using Kayzen.Kloud.Core;
using Kayzen.Kloud.Drive;
using Kayzen.Kloud.Telegram;

namespace Kayzen.Kloud.App.Services;

/// <summary>
/// Assemble les briques de Kayzen Kloud pour le compte connecté : index, cache, moteur, file d'envoi,
/// synchronisation périodique et lecteur virtuel. Les événements arrivent sur des fils de travail.
/// </summary>
public sealed class KloudHost : IAsyncDisposable
{
    private readonly KloudPaths _paths;
    private readonly SettingsStore _settings;
    private TelegramRemoteStore? _remote;
    private BlockCache? _cache;
    private RemoteWorker? _worker;
    private SyncService? _sync;
    private CancellationTokenSource? _syncLoop;

    public KloudHost(KloudPaths paths, SettingsStore settings)
    {
        _paths = paths;
        _settings = settings;
        Credentials = ApiCredentials.Load();
        Drive.StateChanged += () => StateChanged?.Invoke();
        _settings.Saved += Apply;
    }

    public event Action? StateChanged;

    public event Action<TransferStatus>? TransferChanged;

    /// <summary>Message à afficher à l'utilisateur (erreur ou information).</summary>
    public event Action<string>? Notice;

    public ApiCredentials? Credentials { get; }

    public TelegramAccount? Account { get; private set; }

    public KloudIndex? Index { get; private set; }

    public KloudEngine? Engine { get; private set; }

    public DriveHost Drive { get; } = new();

    public TelegramRemoteStore? Remote => _remote;

    public BlockCache? Cache => _cache;

    public bool IsRunning => Engine is not null;

    public bool IsSyncing => _sync?.IsRunning ?? false;

    public SyncReport? LastSync { get; private set; }

    public TransferStatus? LastTransfer { get; private set; }

    public KloudPaths Paths => _paths;

    /// <summary>Compte prêt pour une nouvelle connexion (QR code ou téléphone).</summary>
    public TelegramAccount NewAccount()
    {
        var credentials = Credentials ?? throw new InvalidOperationException("Identifiants Telegram absents de cette version.");
        Account = new TelegramAccount(credentials, _paths.Session);
        return Account;
    }

    /// <summary>Reprise de la session enregistrée au démarrage de l'application.</summary>
    public async Task<bool> ResumeAsync()
    {
        if (Credentials is null || !TelegramAccount.HasSession(_paths.Session))
        {
            return false;
        }

        var account = NewAccount();
        if (!await account.ResumeAsync().ConfigureAwait(false))
        {
            return false;
        }

        await StartAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>Démarre le lecteur pour le compte connecté.</summary>
    public async Task StartAsync()
    {
        var account = Account ?? throw new InvalidOperationException("Aucun compte connecté.");
        var settings = _settings.Current;
        Index = new KloudIndex(_paths.Database);

        // Un autre compte Telegram que la dernière fois : l'index et le cache local ne lui appartiennent pas.
        var userId = account.UserId.ToString(CultureInfo.InvariantCulture);
        if (Index.GetMeta("user-id") is { } previous && previous != userId)
        {
            Index.Reset();
            ClearLocalFolders();
        }

        Index.SetMeta("user-id", userId);
        _cache = new BlockCache(_paths.Cache, (long)settings.CacheMaxGb << 30);
        _remote = new TelegramRemoteStore(account);
        Engine = new KloudEngine(Index, _cache, _remote, _paths.Staging) { Preload = settings.Preload };
        _worker = new RemoteWorker(Engine, _remote);
        _worker.StatusChanged += status =>
        {
            LastTransfer = status;
            TransferChanged?.Invoke(status);
        };
        _worker.Start();
        _sync = new SyncService(Index, _remote, _worker);
        Index.Changed += () => StateChanged?.Invoke();

        if (settings.MountAtStartup && DriveHost.IsDriverInstalled())
        {
            TryMount();
        }

        StartSyncLoop();
        StateChanged?.Invoke();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public bool TryMount()
    {
        if (Engine is null)
        {
            return false;
        }

        try
        {
            var letter = _settings.Current.DriveLetter is { Length: > 0 } l ? l[0] : 'T';
            Drive.Mount(letter, Engine);
            return true;
        }
#pragma warning disable CA1031 // Toute erreur du pilote est montrée à l'utilisateur au lieu de fermer l'application.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            KloudLog.Error("Montage du lecteur impossible", ex);
            Notice?.Invoke("Le lecteur n'a pas pu être monté : " + ex.Message);
            return false;
        }
    }

    public void Unmount() => Drive.Unmount();

    public void OpenInExplorer()
    {
        if (Drive.MountedLetter is { } letter)
        {
            Process.Start(new ProcessStartInfo("explorer.exe", letter + @":\") { UseShellExecute = true });
        }
    }

    /// <summary>Synchronise tout de suite (bouton « Synchroniser maintenant » ou minuterie).</summary>
    public async Task SyncNowAsync(CancellationToken ct = default)
    {
        if (_sync is null)
        {
            return;
        }

        StateChanged?.Invoke();
        try
        {
            var chats = _settings.Current.MirrorChats.Select(c => new MirrorChat(c.Id, c.Title)).ToList();
            var report = await _sync.SyncAsync(chats, ct).ConfigureAwait(false);
            if (report is not null)
            {
                LastSync = report;
                if (report.KloudSkipped)
                {
                    Notice?.Invoke("Synchronisation partielle : des envois sont en cours, vos dossiers seront relus à la prochaine synchronisation.");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
#pragma warning disable CA1031 // Réseau coupé, limite de Telegram : on le signale et on réessaiera au prochain tour.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            KloudLog.Error("Synchronisation", ex);
            Notice?.Invoke("Synchronisation impossible pour le moment : " + ex.Message);
        }
        finally
        {
            StateChanged?.Invoke();
        }
    }

    public async Task<IReadOnlyList<RemoteChat>> ListChatsAsync() =>
        _remote is null ? [] : await _remote.ListChatsAsync(CancellationToken.None).ConfigureAwait(false);

    /// <summary>Déconnecte ce PC : lecteur démonté, session effacée, index et cache locaux vidés.</summary>
    public async Task LogoutAsync()
    {
        await StopAsync().ConfigureAwait(false);
        if (Account is not null)
        {
            await Account.LogoutAsync().ConfigureAwait(false);
            await Account.DisposeAsync().ConfigureAwait(false);
            Account = null;
        }

        using (var index = new KloudIndex(_paths.Database))
        {
            index.Reset();
        }

        ClearLocalFolders();
        StateChanged?.Invoke();
    }

    public int PendingOperations => Index?.PendingOperations() ?? 0;

    private void Apply(AppSettings settings)
    {
        if (_cache is not null)
        {
            _cache.MaxBytes = (long)settings.CacheMaxGb << 30;
        }

        if (Engine is not null)
        {
            Engine.Preload = settings.Preload;
        }

        try
        {
            StartupRegistration.Apply(settings.StartWithWindows);
        }
        catch (UnauthorizedAccessException ex)
        {
            KloudLog.Error("Démarrage avec Windows", ex);
        }

        StartSyncLoop();
    }

    private void StartSyncLoop()
    {
        _syncLoop?.Cancel();
        _syncLoop?.Dispose();
        _syncLoop = null;
        if (_sync is null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _syncLoop = cts;
        var settings = _settings.Current;
        _ = Task.Run(async () =>
        {
            try
            {
                // Première synchronisation dès le démarrage, puis à l'intervalle choisi.
                await SyncNowAsync(cts.Token).ConfigureAwait(false);
                if (!settings.AutoSync)
                {
                    return;
                }

                using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, settings.SyncIntervalMinutes)));
                while (await timer.WaitForNextTickAsync(cts.Token).ConfigureAwait(false))
                {
                    await SyncNowAsync(cts.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    private async Task StopAsync()
    {
        _syncLoop?.Cancel();
        Drive.Unmount();
        if (_worker is not null)
        {
            await _worker.StopAsync().ConfigureAwait(false);
            _worker.Dispose();
            _worker = null;
        }

        Engine?.Dispose();
        Engine = null;
        Index?.Dispose();
        Index = null;
        _sync = null;
        _remote = null;
    }

    private void ClearLocalFolders()
    {
        foreach (var folder in new[] { _paths.Cache, _paths.Staging })
        {
            try
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, recursive: true);
                }
            }
            catch (IOException ex)
            {
                KloudLog.Error("Nettoyage local", ex);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _syncLoop?.Dispose();
        if (Account is not null)
        {
            await Account.DisposeAsync().ConfigureAwait(false);
        }

        Drive.Dispose();
    }
}
