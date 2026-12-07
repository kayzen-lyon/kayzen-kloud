// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Globalization;
using Kayzen.Kloud.Core;
using TL;
using WTelegram;

namespace Kayzen.Kloud.Telegram;

/// <summary>Étape suivante d'une connexion par téléphone.</summary>
public enum LoginStep
{
    Done,
    Code,
    Password,
    SignUpRequired,
}

/// <summary>
/// Compte Telegram de l'utilisateur : connexion (QR code ou téléphone), session chiffrée, déconnexion.
/// Le code et le mot de passe saisis ne sont jamais enregistrés ; seule la session chiffrée l'est.
/// </summary>
public sealed class TelegramAccount : IAsyncDisposable
{
    private readonly ApiCredentials _credentials;
    private readonly string _sessionPath;
    private ProtectedSessionStore? _store;
    private Client? _client;
    private TaskCompletionSource<string>? _passwordRequest;

    public TelegramAccount(ApiCredentials credentials, string sessionPath)
    {
        _credentials = credentials;
        _sessionPath = sessionPath;
        Helpers.Log = (level, message) =>
        {
            // Journal de la bibliothèque : avertissements et erreurs seulement, en local.
            // Jamais écrits : liens de connexion par QR code (tg://login?token=…) et indice du mot de passe.
            if (level >= 3 && !message.Contains("tg://", StringComparison.OrdinalIgnoreCase)
                && !message.Contains("password is needed", StringComparison.OrdinalIgnoreCase))
            {
                KloudLog.Info("Telegram : " + message);
            }
        };
    }

    /// <summary>Le mot de passe de la validation en deux étapes est demandé (connexion par QR code).</summary>
    public event Action? PasswordRequested;

    public Client Client => _client ?? throw new InvalidOperationException("Compte Telegram non connecté.");

    public bool IsLoggedIn => _client?.User is not null;

    public string DisplayName => _client?.User is { } user
        ? (user.first_name + " " + user.last_name).Trim() is { Length: > 0 } name ? name : "@" + user.username
        : string.Empty;

    public long UserId => _client?.UserId ?? 0;

    public static bool HasSession(string sessionPath) => ProtectedSessionStore.Exists(sessionPath);

    /// <summary>Reprend la session enregistrée ; faux si elle n'existe pas ou a été révoquée.</summary>
    public async Task<bool> ResumeAsync()
    {
        if (!HasSession(_sessionPath))
        {
            return false;
        }

        await CreateClientAsync().ConfigureAwait(false);
        try
        {
            await Client.LoginUserIfNeeded().ConfigureAwait(false);
            return IsLoggedIn;
        }
        catch (LoginRequiredException)
        {
            KloudLog.Info($"Session enregistrée refusée : Telegram demande « {_lastRequest} ». Nouvelle connexion nécessaire.");
            await ResetClientAsync(deleteSession: true).ConfigureAwait(false);
            return false;
        }
        catch (RpcException ex) when (ex.Code == 401)
        {
            KloudLog.Info($"Session enregistrée refusée par Telegram ({ex.Message}). Nouvelle connexion nécessaire.");
            await ResetClientAsync(deleteSession: true).ConfigureAwait(false);
            return false;
        }
    }

    /// <summary>Dernière information demandée par la bibliothèque (nom seulement, jamais la valeur).</summary>
    private string? _lastRequest;

    /// <summary>Connexion par QR code : <paramref name="onQrCode"/> reçoit le lien à afficher (renouvelé régulièrement).</summary>
    public async Task LoginWithQrCodeAsync(Action<string> onQrCode, CancellationToken ct)
    {
        await CreateClientAsync().ConfigureAwait(false);
        await Client.LoginWithQRCode((url, _) => onQrCode(url), null, false, ct).ConfigureAwait(false);
    }

    /// <summary>Connexion par numéro de téléphone, en plusieurs appels (numéro, code reçu, mot de passe).</summary>
    public async Task<LoginStep> LoginWithPhoneAsync(string value)
    {
        if (_client is null)
        {
            await CreateClientAsync().ConfigureAwait(false);
        }

        var next = await Client.Login(value).ConfigureAwait(false);
        return next switch
        {
            null => LoginStep.Done,
            "verification_code" => LoginStep.Code,
            "password" => LoginStep.Password,
            _ => LoginStep.SignUpRequired,
        };
    }

    /// <summary>Réponse de l'interface à une demande de mot de passe (connexion par QR code).</summary>
    public void ProvidePassword(string password) => _passwordRequest?.TrySetResult(password);

    public void CancelPassword() => _passwordRequest?.TrySetCanceled();

    /// <summary>Déconnecte ce PC du compte Telegram et efface la session locale.</summary>
    public async Task LogoutAsync()
    {
        if (_client is not null)
        {
            try
            {
                await _client.Auth_LogOut().ConfigureAwait(false);
            }
            catch (RpcException ex)
            {
                KloudLog.Error("Déconnexion Telegram", ex);
            }
        }

        await ResetClientAsync(deleteSession: true).ConfigureAwait(false);
    }

    /// <summary>Abandonne une connexion en cours et repart de zéro.</summary>
    public Task CancelLoginAsync() => ResetClientAsync(deleteSession: !IsLoggedIn);

    private async Task CreateClientAsync()
    {
        await ResetClientAsync(deleteSession: false).ConfigureAwait(false);
        _store = new ProtectedSessionStore(_sessionPath);
        _client = new Client(Config, _store)
        {
            // Les attentes imposées par Telegram (FLOOD_WAIT) jusqu'à 2 minutes sont respectées automatiquement.
            FloodRetryThreshold = 120,
        };
    }

    private async Task ResetClientAsync(bool deleteSession)
    {
        if (_client is not null)
        {
            await _client.DisposeAsync().ConfigureAwait(false);
            _client = null;
        }

        if (_store is not null)
        {
            await _store.DisposeAsync().ConfigureAwait(false);
            _store = null;
        }

        if (deleteSession && File.Exists(_sessionPath))
        {
            File.Delete(_sessionPath);
        }
    }

    private string? Config(string what) => (_lastRequest = what) switch
    {
        "api_id" => _credentials.ApiId.ToString(CultureInfo.InvariantCulture),
        "api_hash" => _credentials.ApiHash,
        "device_model" => "PC Windows (Kayzen Kloud)",
        "system_version" => Environment.OSVersion.VersionString,
        "app_version" => "Kayzen Kloud " + (typeof(TelegramAccount).Assembly.GetName().Version?.ToString(3) ?? "0.1"),
        "system_lang_code" or "lang_code" => "fr",
        "password" => WaitForPassword(),
        // À la reprise, la bibliothèque vérifie le compte de la session : -1 accepte celui qui y est enregistré
        // (sans cela, elle redemande le numéro de téléphone à chaque lancement).
        "user_id" => "-1",
        "phone_number" or "verification_code" or "email" or "email_verification_code" or "first_name" or "last_name"
            => throw new LoginRequiredException(),
        _ => null,
    };

    /// <summary>
    /// Appelé par la bibliothèque sur son propre fil pendant la connexion par QR code :
    /// on attend que l'utilisateur saisisse son mot de passe dans la fenêtre.
    /// </summary>
    private string WaitForPassword()
    {
        _passwordRequest = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        PasswordRequested?.Invoke();
        try
        {
            return _passwordRequest.Task.GetAwaiter().GetResult();
        }
        catch (TaskCanceledException)
        {
            throw new LoginRequiredException();
        }
    }

    public async ValueTask DisposeAsync() => await ResetClientAsync(deleteSession: false).ConfigureAwait(false);
}

/// <summary>La session n'est plus valable : une nouvelle connexion est nécessaire.</summary>
public sealed class LoginRequiredException : Exception
{
    public LoginRequiredException()
        : base("Connexion à Telegram nécessaire.")
    {
    }

    public LoginRequiredException(string message)
        : base(message)
    {
    }

    public LoginRequiredException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
