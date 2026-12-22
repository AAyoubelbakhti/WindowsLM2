using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LinkManager2.Data;
using LinkManager2.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace LinkManager2;

/// <summary>What the menu of the page does with all the links, the categories, the tags and the session.</summary>
public sealed partial class MainPage : Page
{
    private const string WebApp = "https://lm.aelbak.dev/app";

    private async void OnShareCollectionClick(object sender, RoutedEventArgs e) =>
        await CreateCollectionAsync(Visible);

    /// <summary>Creates a collection with <paramref name="rows"/>, but those the server does not have yet, which it could not show; how many stay out is told.</summary>
    private async Task CreateCollectionAsync(IEnumerable<ItemViewModel> rows)
    {
        var chosen = rows.Select(row => row.Id).ToList();
        var ids = chosen.Except(App.State.UnsentItems()).ToList();
        if (ids.Count == 0)
        {
            SetStatus(Strings.Get(chosen.Count == 0 ? "Actions_NoVisibleLinks" : "Actions_NoneSent"));
            return;
        }
        await new ShareCollectionDialog(ids, chosen.Count - ids.Count) { XamlRoot = XamlRoot }.ShowGuardedAsync();
    }

    private async void OnArchivedClick(object sender, RoutedEventArgs e)
    {
        var dialog = new ArchivedDialog() { XamlRoot = XamlRoot };
        await dialog.ShowGuardedAsync();
        if (dialog.Changed)
            await SyncAsync();
    }

    private async void OnManageSharedClick(object sender, RoutedEventArgs e)
    {
        var titles = App.State.Items.ToDictionary(i => i.Id, i => i.Title);
        await new SharedDialog(titles) { XamlRoot = XamlRoot }.ShowGuardedAsync();
    }

    private async void OnManageCategoriesClick(object sender, RoutedEventArgs e) =>
        await ManageAsync(
            "Actions_ManageCategoriesTitle",
            new ListOperations(
                async () => [.. (await App.State.AskAsync(r => r.ListCategoriesAsync())).Select(c => new ListEntry(c.Id, c.Name))],
                name => App.State.AddCategoryAsync(name),
                (id, name) => App.State.AskAsync(r => r.RenameCategoryAsync(id, name)),
                id => App.State.AskAsync(r => r.DeleteCategoryAsync(id)),
                "Error_CategoryTaken"
            )
        );

    private async void OnManageTagsClick(object sender, RoutedEventArgs e) =>
        await ManageAsync(
            "Actions_ManageTagsTitle",
            new ListOperations(
                async () => [.. (await App.State.AskAsync(r => r.ListTagsAsync())).Select(t => new ListEntry(t.Id, t.Name))],
                name => App.State.AddTagAsync(name),
                (id, name) => App.State.AskAsync(r => r.RenameTagAsync(id, name)),
                id => App.State.AskAsync(r => r.DeleteTagAsync(id)),
                "Error_TagTaken"
            )
        );

    private async Task ManageAsync(string titleKey, ListOperations operations)
    {
        await new ManageListDialog(Strings.Get(titleKey), operations) { XamlRoot = XamlRoot }.ShowGuardedAsync();
        await SyncAsync();
    }

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
            foreach (var extension in new[] { ".json", ".db", ".sqlite", ".sqlite3" })
                picker.FileTypeFilter.Add(extension);
            if (await picker.PickSingleFileAsync() is not { } file)
                return;
            SetStatus(Strings.Get("Actions_Importing"));
            var result = await ImportExportService.ImportFileAsync(App.State, file.Path);
            RefreshVisible();
            App.MainWindow.SetStatus(result.Describe());
        }
        catch (Exception ex)
        {
            RefreshVisible();
            App.MainWindow.SetStatus(Strings.Format("Actions_ImportError", Failure.Describe(ex)));
        }
    }

    private async void OnExportClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileSavePicker();
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.MainWindow));
            picker.FileTypeChoices.Add("JSON", [".json"]);
            picker.SuggestedFileName = $"linkmanager-export-{DateTime.Now:yyyyMMdd}";
            if (await picker.PickSaveFileAsync() is not { } file)
                return;
            await ImportExportService.ExportJsonAsync(App.State, file.Path);
            SetStatus(Strings.Format("Actions_Exported", file.Path));
        }
        catch (Exception ex)
        {
            SetStatus(Strings.Format("Actions_ExportError", Failure.DescribeLocal(ex)));
        }
    }

    /// <summary>Checks every link, which takes long enough for the user to be on another page by the end: it is told wherever they are.</summary>
    private async void OnCheckLinksClick(object sender, RoutedEventArgs e)
    {
        SetStatus(Strings.Get("Actions_CheckingLinks"));
        try
        {
            if (await App.State.AskWebAsync(WebApi.CheckAllLinksAsync) is not { } summary)
            {
                App.MainWindow.SetStatus(Strings.Get("Actions_CheckLinksFailed"));
                return;
            }
            await App.State.ReloadItemsAsync();
            RefreshVisible();
            App.MainWindow.SetStatus(
                summary.Pending > 0
                    ? Strings.Format("Actions_CheckLinksPending", summary.Checked, summary.Broken, summary.Pending)
                    : Strings.Format("Actions_CheckLinksDone", summary.Checked, summary.Broken, summary.Ok)
            );
        }
        catch (Exception ex)
        {
            App.MainWindow.SetStatus(Strings.Format("Actions_CheckLinksError", Failure.Describe(ex)));
        }
    }

    private async void OnReloadShortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = TakesShortcuts;
        if (TakesShortcuts)
            await ReloadAsync();
    }

    private async void OnReloadClick(object sender, RoutedEventArgs e) => await ReloadAsync();

    private async Task ReloadAsync()
    {
        SetStatus(Strings.Get("Actions_Reloading"));
        if (await SyncAsync())
            SetStatus(Strings.Count("Actions_ItemCountOne", "Actions_ItemCountMany", App.State.Items.Count));
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) =>
        App.MainWindow.Open(typeof(Settings.SettingsPage));

    private void OnOpenWebClick(object sender, RoutedEventArgs e)
    {
        try
        {
            ItemActions.OpenPage(WebApp);
        }
        catch (Exception ex)
        {
            Diagnostics.Log("open web", ex);
            SetStatus(Strings.Get("Error_Browser"));
        }
    }

    private async void OnHelpClick(object sender, RoutedEventArgs e) => await App.MainWindow.ShowShortcutsAsync();

    private async void OnSignOutClick(object sender, RoutedEventArgs e) => await AccountExit.SignOutAsync(XamlRoot);
}
