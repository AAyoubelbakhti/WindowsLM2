using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using LinkManager2.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Dialogs;

/// <summary>What is shared in public, with its address to copy and the way to stop sharing it.</summary>
public sealed partial class SharedDialog : ContentDialog
{
    private const string WebBase = "https://lm.aelbak.dev";

    private readonly IReadOnlyDictionary<string, string> _itemTitles;
    private readonly ObservableCollection<ShareEntry> _entries = [];
    private readonly SingleChange _changes;

    public SharedDialog(IReadOnlyDictionary<string, string> itemTitles)
    {
        InitializeComponent();
        _changes = new SingleChange(this, StatusBar);
        _itemTitles = itemTitles;
        ItemsList.ItemsSource = _entries;
        Loaded += async (_, _) => await ReadAsync();
    }

    private ShareEntry? Selected => ItemsList.SelectedItem as ShareEntry;

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var on = Selected is not null;
        CopyButton.IsEnabled = on;
        RevokeButton.IsEnabled = on;
        RevokeConfirmText.Text = Selected is null
            ? string.Empty
            : Strings.Format("Shared_RevokeConfirm", Selected.Title);
    }

    private async Task ReadAsync()
    {
        try
        {
            var links = await App.State.AskAsync(r => r.ListShareLinksAsync());
            var collections = await App.State.AskAsync(r => r.ListShareCollectionsAsync());
            var archived = links.All(l => _itemTitles.ContainsKey(l.ItemId))
                ? []
                : (await App.State.AskAsync(r => r.ListArchivedAsync())).ToDictionary(i => i.Id, i => i.Title);
            foreach (var l in links)
            {
                var isArchived = archived.TryGetValue(l.ItemId, out var name);
                name ??= _itemTitles.GetValueOrDefault(l.ItemId) ?? Strings.Get("Shared_LinkFallback");
                _entries.Add(
                    new ShareEntry(
                        IsCollection: false,
                        Token: l.Token,
                        Title: Strings.Format("Shared_LinkTitle", name),
                        Subtitle: Strings.Format(
                            isArchived ? "Shared_SubtitleArchived" : "Shared_Subtitle",
                            l.ViewCount,
                            ExpiryLabel(l.ExpiresAt)
                        ),
                        Url: $"{WebBase}/s/{l.Token}"
                    )
                );
            }
            foreach (var c in collections)
            {
                _entries.Add(
                    new ShareEntry(
                        IsCollection: true,
                        Token: c.Token,
                        Title: Strings.Format("Shared_CollectionTitle", c.Name),
                        Subtitle: Strings.Format(
                            "Shared_Subtitle",
                            c.ViewCount,
                            ExpiryLabel(c.ExpiresAt)
                        ),
                        Url: $"{WebBase}/c/{c.Token}"
                    )
                );
            }
            StatusBar.Tell(
                InfoBarSeverity.Informational,
                _entries.Count == 0
                    ? Strings.Get("Shared_Count_None")
                    : Strings.Count("Shared_Count_One", "Shared_Count_Many", _entries.Count)
            );
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Failure.Describe(ex));
        }
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry)
            return;
        try
        {
            ItemActions.Copy(entry.Url);
            StatusBar.Tell(InfoBarSeverity.Success, Strings.Get("Shared_Copied"));
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Failure.Describe(ex));
        }
    }

    private async void OnRevokeConfirmClick(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry)
            return;
        RevokeFlyout.Hide();
        var revoked = await _changes.RunAsync(() =>
            App.State.AskAsync(r =>
                entry.IsCollection ? r.RevokeShareCollectionAsync(entry.Token) : r.RevokeShareLinkAsync(entry.Token)
            )
        );
        if (!revoked)
            return;
        ItemsList.TakeOut(_entries, entry);
        StatusBar.Tell(InfoBarSeverity.Success, Strings.Get("Shared_Revoked"));
    }

    private static string ExpiryLabel(DateTime? expiresAt)
    {
        if (expiresAt is null)
            return Strings.Get("Shared_NoExpiry");
        return expiresAt.Value.ToUniversalTime() <= DateTime.UtcNow
            ? Strings.Get("Shared_Expired")
            : Strings.Format("Shared_Expires", expiresAt.Value.ToLocalTime());
    }

    private sealed record ShareEntry(
        bool IsCollection,
        string Token,
        string Title,
        string Subtitle,
        string Url
    )
    {
        public override string ToString() => $"{Title}, {Subtitle}";
    }
}
