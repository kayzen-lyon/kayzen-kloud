// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Globalization;
using System.Reflection;

namespace Kayzen.Kloud.Telegram;

/// <summary>
/// Identifiants de l'application Kayzen Kloud auprès de Telegram (my.telegram.org).
/// Ils sont injectés à la compilation depuis un fichier local non versionné (telegram-api.local.props)
/// ou lus dans les variables d'environnement KAYZEN_KLOUD_API_ID / KAYZEN_KLOUD_API_HASH (développement).
/// </summary>
public sealed record ApiCredentials(int ApiId, string ApiHash)
{
    public static ApiCredentials? Load()
    {
        var id = Environment.GetEnvironmentVariable("KAYZEN_KLOUD_API_ID") ?? Metadata("TelegramApiId");
        var hash = Environment.GetEnvironmentVariable("KAYZEN_KLOUD_API_HASH") ?? Metadata("TelegramApiHash");
        return int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var apiId) && apiId > 0
               && hash is { Length: 32 } && hash.All(Uri.IsHexDigit)
            ? new ApiCredentials(apiId, hash)
            : null;
    }

    private static string? Metadata(string key) =>
        Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == key)?.Value is { Length: > 0 } value ? value : null;
}
