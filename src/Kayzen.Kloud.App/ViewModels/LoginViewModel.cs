// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kayzen.Kloud.App.Services;
using Kayzen.Kloud.Core;
using Kayzen.Kloud.Telegram;
using QRCoder;
using TL;

namespace Kayzen.Kloud.App.ViewModels;

public enum PhoneStep
{
    Number,
    Code,
    Password,
}

/// <summary>Connexion au compte Telegram, par QR code (par défaut) ou par numéro de téléphone.</summary>
public sealed partial class LoginViewModel(KloudHost host, Func<Task> onLoggedIn) : ViewModelBase, IDisposable
{
    private CancellationTokenSource? _qr;
    private TelegramAccount? _account;

    public bool IsConfigured => host.Credentials is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPhoneMode))]
    public partial bool IsQrMode { get; set; } = true;

    public bool IsPhoneMode => !IsQrMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQrImage))]
    public partial Bitmap? QrImage { get; set; }

    public bool HasQrImage => QrImage is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNumberStep), nameof(IsCodeStep), nameof(IsPasswordStep), nameof(SubmitLabel))]
    public partial PhoneStep Step { get; set; }

    public bool IsNumberStep => Step == PhoneStep.Number;

    public bool IsCodeStep => Step == PhoneStep.Code;

    public bool IsPasswordStep => Step == PhoneStep.Password || NeedsQrPassword;

    public string SubmitLabel => Step switch
    {
        PhoneStep.Number => "Recevoir le code",
        PhoneStep.Code => "Valider le code",
        _ => "Se connecter",
    };

    /// <summary>Connexion par QR code d'un compte protégé par un mot de passe (validation en deux étapes).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPasswordStep))]
    public partial bool NeedsQrPassword { get; set; }

    [ObservableProperty]
    public partial string PhoneNumber { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Code { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Password { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string? Error { get; set; }

    public void Begin()
    {
        if (IsConfigured)
        {
            StartQr();
        }
    }

    [RelayCommand]
    private void UseQrCode()
    {
        IsQrMode = true;
        StartQr();
    }

    [RelayCommand]
    private async Task UsePhoneAsync()
    {
        await StopQrAsync();
        IsQrMode = false;
        Step = PhoneStep.Number;
        Error = null;
        _account = host.NewAccount();
    }

    private void StartQr()
    {
        _qr?.Cancel();
        _qr?.Dispose();
        _qr = new CancellationTokenSource();
        var ct = _qr.Token;
        Error = null;
        QrImage = null;
        NeedsQrPassword = false;
        Password = string.Empty;
        var account = _account = host.NewAccount();
        account.PasswordRequested += () => Dispatcher.UIThread.Post(() => NeedsQrPassword = true);

        _ = Task.Run(async () =>
        {
            try
            {
                await account.LoginWithQrCodeAsync(url => Dispatcher.UIThread.Post(() => QrImage = RenderQr(url)), ct);
                await Dispatcher.UIThread.InvokeAsync(FinishAsync);
            }
            catch (OperationCanceledException)
            {
            }
            catch (LoginRequiredException)
            {
                Dispatcher.UIThread.Post(() => Error = "Connexion annulée. Rescannez le QR code pour réessayer.");
            }
#pragma warning disable CA1031 // Toute erreur de connexion est affichée, avec la possibilité de recommencer.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                KloudLog.Error("Connexion par QR code", ex);
                Dispatcher.UIThread.Post(() => Error = Explain(ex));
            }
        }, ct);
    }

    private async Task StopQrAsync()
    {
        if (_qr is not null)
        {
            await _qr.CancelAsync();
            _qr.Dispose();
            _qr = null;
        }

        _account?.CancelPassword();
        if (_account is not null)
        {
            await _account.CancelLoginAsync();
        }
    }

    public void Dispose()
    {
        _qr?.Cancel();
        _qr?.Dispose();
        _qr = null;
    }

    [RelayCommand]
    private void RefreshQr() => StartQr();

    [RelayCommand]
    private async Task SubmitAsync()
    {
        Error = null;
        if (NeedsQrPassword)
        {
            if (Password.Length == 0)
            {
                Error = "Saisissez le mot de passe de votre compte Telegram.";
                return;
            }

            IsBusy = true;
            _account?.ProvidePassword(Password);
            Password = string.Empty;
            return; // La connexion par QR code se termine d'elle-même.
        }

        var value = Step switch
        {
            PhoneStep.Number => PhoneNumber.Replace(" ", string.Empty, StringComparison.Ordinal),
            PhoneStep.Code => Code.Trim(),
            _ => Password,
        };
        if (value.Length == 0)
        {
            Error = Step == PhoneStep.Number ? "Saisissez votre numéro au format international (+33…)." : "Ce champ est vide.";
            return;
        }

        if (Step == PhoneStep.Number && !value.StartsWith('+'))
        {
            Error = "Le numéro doit commencer par l'indicatif du pays, par exemple +33 6 12 34 56 78.";
            return;
        }

        IsBusy = true;
        try
        {
            _account ??= host.NewAccount();
            var account = _account;
            var next = await Task.Run(() => account.LoginWithPhoneAsync(value));
            Password = string.Empty;
            switch (next)
            {
                case LoginStep.Done:
                    await FinishAsync();
                    break;
                case LoginStep.Code:
                    Step = PhoneStep.Code;
                    break;
                case LoginStep.Password:
                    Step = PhoneStep.Password;
                    break;
                default:
                    Error = "Ce numéro n'a pas de compte Telegram. Créez d'abord votre compte dans l'application Telegram.";
                    break;
            }
        }
#pragma warning disable CA1031 // Code faux, numéro invalide, réseau : le message est affiché, la saisie peut être corrigée.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            KloudLog.Error("Connexion par téléphone", ex);
            Error = Explain(ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task FinishAsync()
    {
        IsBusy = true;
        try
        {
            NeedsQrPassword = false;
            QrImage = null;
            await onLoggedIn();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static Bitmap RenderQr(string url)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        using var stream = new MemoryStream(png);
        return new Bitmap(stream);
    }

    /// <summary>Messages de Telegram traduits en phrases compréhensibles.</summary>
    private static string Explain(Exception ex) => ex switch
    {
        RpcException { Message: "PHONE_NUMBER_INVALID" } => "Numéro de téléphone invalide.",
        RpcException { Message: "PHONE_CODE_INVALID" } => "Code incorrect. Vérifiez le code reçu dans l'application Telegram.",
        RpcException { Message: "PHONE_CODE_EXPIRED" } => "Ce code a expiré : demandez-en un nouveau.",
        RpcException { Message: "PASSWORD_HASH_INVALID" } => "Mot de passe incorrect.",
        RpcException { Message: "PHONE_NUMBER_BANNED" } => "Ce numéro est bloqué par Telegram.",
        RpcException { Code: 420 } => "Telegram demande de patienter avant un nouvel essai. Réessayez dans quelques minutes.",
        HttpRequestException or IOException or System.Net.Sockets.SocketException => "Pas de connexion à Telegram. Vérifiez votre accès à Internet.",
        _ => "Connexion impossible : " + ex.Message,
    };
}
