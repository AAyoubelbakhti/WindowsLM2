using System;
using LinkManager2.Data;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Dialogs;

/// <summary>Sends a link by email, and stays open until it is sent.</summary>
public sealed partial class EmailShareDialog : ContentDialog
{
    private readonly string _itemId;

    public EmailShareDialog(string itemId, string itemTitle)
    {
        InitializeComponent();
        _itemId = itemId;
        MessageBox.MaxLength = WebApi.MaxShareMessage;
        ItemLabel.Text = Strings.Format("EmailShare_ItemLabel", itemTitle);
    }

    private async void OnSendClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        var def = args.GetDeferral();
        try
        {
            var email = EmailBox.Text.Trim();
            if (email.Length == 0 || !email.Contains('@'))
            {
                StatusBar.Tell(InfoBarSeverity.Warning, Strings.Get("EmailShare_InvalidEmail"));
                EmailBox.Focus(FocusState.Programmatic);
                return;
            }

            StatusBar.Tell(InfoBarSeverity.Informational, Strings.Get("EmailShare_Sending"));

            var error = await App.State.AskWebAsync(session =>
                WebApi.SendEmailAsync(_itemId, email, MessageBox.Text.Trim(), session)
            );
            if (error is null)
            {
                args.Cancel = false;
                return;
            }
            StatusBar.Tell(InfoBarSeverity.Error, error);
        }
        catch (Exception ex)
        {
            StatusBar.Tell(InfoBarSeverity.Error, Failure.Describe(ex));
        }
        finally
        {
            def.Complete();
        }
    }
}
