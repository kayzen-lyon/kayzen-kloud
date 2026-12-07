// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Globalization;
using DokanNet.Logging;
using Kayzen.Kloud.Core;

namespace Kayzen.Kloud.Drive;

/// <summary>Avertissements et erreurs de DokanNet (exceptions dans les appels du pilote) envoyés au journal local.</summary>
internal sealed class DokanLog : ILogger
{
    public bool DebugEnabled => false;

    public void Debug(string message, params object[] args)
    {
    }

    public void Info(string message, params object[] args)
    {
    }

    public void Warn(string message, params object[] args) => Write("avertissement", message, args);

    public void Error(string message, params object[] args) => Write("erreur", message, args);

    public void Fatal(string message, params object[] args) => Write("erreur grave", message, args);

    private static void Write(string level, string message, object[] args) =>
        KloudLog.Info($"Dokan ({level}) : " + (args.Length == 0 ? message : string.Format(CultureInfo.InvariantCulture, message, args)));
}
