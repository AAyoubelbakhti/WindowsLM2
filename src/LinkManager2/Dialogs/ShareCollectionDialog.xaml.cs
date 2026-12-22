using System;
using System.Collections.Generic;
using LinkManager2.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Dialogs;

/// <summary>Creates a public page with several links, which anyone who has its address can open until it expires.</summary>
public sealed partial class ShareCollectionDialog : ContentDialog
{
    private const string PublicBase = "https://lm.aelbak.dev";

    private readonly IReadOnlyList<string> _itemIds;

    public ShareCollectionDialog(IReadOnlyList<string> itemIds, int leftOut)
    {
        InitializeComponent();
        _itemIds = itemIds;
        CountLabel.Text = Strings.Count("ShareCollection_CountOne", "ShareCollection_CountMany", itemIds.Count);
        if (leftOut > 0)
            CountLabel.Text += $" {Strings.Count("ShareCollection_LeftOutOne", "ShareCollection_LeftOutMany", leftOut)}";
        AutomationProperties.SetHelpText(NameBox, CountLabel.Text);

        foreach (var expiry in LinkExpiry.Offered)
            ExpiresCombo.Items.Add(expiry);
        ExpiresCombo.SelectedIndex = LinkExpiry.DefaultIndex;
    }

    private async void OnGenerateClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        var def = args.GetDeferral();
        try
        {
            StatusBar.Tell(InfoBarSeverity.Informational, Strings.Get("Dialog_Generating"));
            var exp = (LinkExpiry)ExpiresCombo.SelectedItem;
            var token = await App.State.AskAsync(r => r.CreateShareCollectionAsync(NameBox.Text, _itemIds, exp.Days));
            ResultBox.Text = $"{PublicBase}/c/{token}";
            CopyButton.IsEnabled = true;
            DefaultButton = ContentDialogButton.None;
            OpenButton.IsEnabled = true;
            ResultBox.Focus(FocusState.Programmatic);
            StatusBar.Tell(InfoBarSeverity.Success, Strings.Get("ShareCollection_Created"));
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Failure.Describe(ex, missingKey: "ShareCollection_ItemGone"));
        }
        finally
        {
            def.Complete();
        }
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            ItemActions.Copy(ResultBox.Text);
            StatusBar.Tell(InfoBarSeverity.Success, Strings.Get("Dialog_UrlCopied"));
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Failure.Describe(ex));
        }
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        try
        {
            ItemActions.OpenPage(ResultBox.Text);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("open collection", ex);
            StatusBar.Tell(InfoBarSeverity.Error, Strings.Get("Error_Browser"));
        }
    }
}
