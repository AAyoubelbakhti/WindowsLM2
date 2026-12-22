using Microsoft.UI.Xaml.Controls;

namespace LinkManager2.Dialogs;

/// <summary>What is being created from a dialog, one after another, so that saving can wait for it and nothing asked for is left out.</summary>
internal sealed class Creations(InfoBar status)
{
    private Task<bool> _last = Task.FromResult(true);

    /// <summary>
    /// Creates what <paramref name="box"/> names with <paramref name="create"/>, which returns whether it went well,
    /// after what was asked for before. The box is left free for another name, and gets this one back if it fails.
    /// </summary>
    public Task Add(TextBox box, Func<string, Task<bool>> create)
    {
        if (box.TakeName(status) is not { } name)
            return Task.CompletedTask;
        box.Text = string.Empty;
        return _last = RunAfterAsync(_last, box, name, create);
    }

    /// <summary>Creates what is written in <paramref name="box"/>, if anything, as saving would lose it.</summary>
    public void AddWritten(TextBox box, Func<string, Task<bool>> create)
    {
        if (!string.IsNullOrWhiteSpace(box.Text))
            _ = Add(box, create);
    }

    /// <summary>Waits for what is under way and returns whether all of it went well; a failure from before has been told already.</summary>
    public async Task<bool> SettleAsync() => _last.IsCompleted || await _last;

    private static async Task<bool> RunAfterAsync(
        Task<bool> previous,
        TextBox box,
        string name,
        Func<string, Task<bool>> create
    )
    {
        var wentWell = previous.IsCompleted || await previous;
        if (await create(name))
            return wentWell;
        if (box.Text.Length == 0)
            box.Text = name;
        return false;
    }
}
