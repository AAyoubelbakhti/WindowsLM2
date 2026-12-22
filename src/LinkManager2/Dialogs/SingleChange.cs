using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Dialogs;

/// <summary>The changes a dialog makes one at a time. It stays open while one is under way, as how it ended has to be told there.</summary>
internal sealed class SingleChange
{
    private readonly InfoBar _status;
    private bool _underWay;

    public SingleChange(ContentDialog dialog, InfoBar status)
    {
        _status = status;
        dialog.Closing += (_, args) => args.Cancel = TellIfUnderWay();
    }

    /// <summary>Makes <paramref name="change"/>, unless another is under way, and returns whether it was made; if not, it says why, with the text <paramref name="takenKey"/> for a name already taken.</summary>
    public async Task<bool> RunAsync(Func<Task> change, string takenKey = "Error_TitleTaken")
    {
        if (TellIfUnderWay())
            return false;
        _underWay = true;
        try
        {
            await change();
            return true;
        }
        catch (Exception ex)
        {
            _status.Tell(InfoBarSeverity.Error, Failure.Describe(ex, takenKey));
            return false;
        }
        finally
        {
            _underWay = false;
        }
    }

    private bool TellIfUnderWay()
    {
        if (_underWay)
            _status.Tell(InfoBarSeverity.Informational, Strings.Get("Dialog_Busy"));
        return _underWay;
    }
}
