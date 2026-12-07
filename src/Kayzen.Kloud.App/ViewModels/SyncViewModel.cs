// SPDX-License-Identifier: FSL-1.1-ALv2
// Copyright (c) 2026 Kayzen

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kayzen.Kloud.App.Services;
using Kayzen.Kloud.Core;

namespace Kayzen.Kloud.App.ViewModels;

/// <summary>Discussion proposée à la synchronisation dans le dossier « Telegram » du lecteur.</summary>
public sealed partial class ChatChoice(long id, string title, string kind) : ObservableObject
{
    public long Id { get; } = id;

    public string Title { get; } = title;

    public string Kind { get; } = kind;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

public sealed record IntervalChoice(int Minutes, string Label);

/// <summary>Synchronisation : discussions copiées en lecture seule et synchronisation automatique.</summary>
public sealed partial class SyncViewModel(KloudHost host, SettingsStore settings) : ViewModelBase
{
    public ObservableCollection<ChatChoice> Chats { get; } = [];

    public IReadOnlyList<IntervalChoice> Intervals { get; } =
    [
        new(5, "Toutes les 5 minutes"),
        new(15, "Toutes les 15 minutes"),
        new(30, "Toutes les 30 minutes"),
        new(60, "Toutes les heures"),
    ];

    [ObservableProperty]
    public partial bool AutoSync { get; set; }

    [ObservableProperty]
    public partial IntervalChoice? SelectedInterval { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoChats))]
    public partial bool IsLoading { get; set; }

    public bool HasNoChats => !IsLoading && Chats.Count == 0;

    [ObservableProperty]
    public partial bool IsSyncing { get; set; }

    [ObservableProperty]
    public partial string LastSyncText { get; set; } = "jamais";

    [ObservableProperty]
    public partial string? Message { get; set; }

    /// <summary>Recharge les réglages et la liste des discussions du compte.</summary>
    public void Refresh()
    {
        var current = settings.Current;
        AutoSync = current.AutoSync;
        SelectedInterval = Intervals.FirstOrDefault(i => i.Minutes == current.SyncIntervalMinutes) ?? Intervals[1];
        Message = null;
        RefreshStatus();
        _ = LoadChatsAsync();
    }

    public void RefreshStatus()
    {
        IsSyncing = host.IsSyncing;
        LastSyncText = IsSyncing ? "en cours…" : Format.When(host.LastSync?.FinishedUtc);
    }

    private async Task LoadChatsAsync()
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        try
        {
            var chats = await Task.Run(host.ListChatsAsync);
            var selected = settings.Current.MirrorChats.Select(c => c.Id).ToHashSet();
            Chats.Clear();
            foreach (var chat in chats)
            {
                Chats.Add(new ChatChoice(chat.Id, chat.Title, chat.Kind) { IsSelected = selected.Contains(chat.Id) });
            }
        }
#pragma warning disable CA1031 // Liste indisponible (réseau) : message affiché, les réglages restent modifiables.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            KloudLog.Error("Liste des discussions", ex);
            Message = "La liste de vos discussions n'a pas pu être chargée : " + ex.Message;
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(HasNoChats));
        }
    }

    [RelayCommand]
    private void Save()
    {
        // Les discussions déjà choisies mais absentes de la liste (non chargée) sont conservées.
        var shown = Chats.Select(c => c.Id).ToHashSet();
        var kept = settings.Current.MirrorChats.Where(c => !shown.Contains(c.Id));
        var chosen = Chats.Where(c => c.IsSelected).Select(c => new MirrorChatSetting(c.Id, c.Title));
        settings.Save(settings.Current with
        {
            AutoSync = AutoSync,
            SyncIntervalMinutes = SelectedInterval?.Minutes ?? 15,
            MirrorChats = kept.Concat(chosen).ToList(),
        });
        Message = "Réglages enregistrés. La synchronisation démarre.";
        RefreshStatus();
    }

    [RelayCommand]
    private async Task SyncNowAsync()
    {
        IsSyncing = true;
        LastSyncText = "en cours…";
        await Task.Run(() => host.SyncNowAsync());
        RefreshStatus();
    }
}
