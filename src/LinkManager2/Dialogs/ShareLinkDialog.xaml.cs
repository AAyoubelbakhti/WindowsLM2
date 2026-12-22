using System;
using LinkManager2.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Dialogs;

/// <summary>Creates a public link to an item, which anyone who has it can open until it expires.</summary>
public sealed partial class ShareLinkDialog : ContentDialog
{
    private const string PublicBase = "https://lm.aelbak.dev";

    private readonly string _itemId;

    public ShareLinkDialog(string itemId, string itemTitle)
    {
        InitializeComponent();
        _itemId = itemId;
        ItemLabel.Text = Strings.Format("ShareLink_Item", itemTitle);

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
            var link = await App.State.AskAsync(r => r.CreateShareLinkAsync(_itemId, exp.Days));
            ResultBox.Text = $"{PublicBase}/s/{link.Token}";
            CopyButton.IsEnabled = true;
            DefaultButton = ContentDialogButton.None;
            ResultBox.Focus(FocusState.Programmatic);
            StatusBar.Tell(InfoBarSeverity.Success, Strings.Get("ShareLink_Generated"));
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Failure.Describe(ex, missingKey: "Repo_ItemGone"));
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
}
