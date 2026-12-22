using System.ComponentModel;
using LinkManager2.Data;

namespace LinkManager2;

/// <summary>
/// Observable row view model over an <see cref="Item"/>. Raises change notifications so
/// per-row edits (favorite toggled, broken status) can update the UI without reloading the list.
/// </summary>
public sealed class ItemViewModel : INotifyPropertyChanged
{
    private Item _item;

    public event PropertyChangedEventHandler? PropertyChanged;

    public Item Source => _item;

    public string Id => _item.Id;
    public string Title => _item.Title;
    public string Value => _item.Value;
    public bool IsFavorite => _item.IsFavorite;
    public bool IsBroken => _item.LinkStatus == LinkStatuses.Broken;

    /// <summary>Whether a change to it waits on this device to be sent.</summary>
    public bool IsWaiting { get; private set; }

    public string CategoryName { get; private set; }

    /// <summary>What the screen reader says of the row first: the title, then what stands out of it.</summary>
    public string AccessibleName
    {
        get
        {
            var parts = new List<string> { _item.Title };
            if (_item.IsFavorite)
                parts.Add(Strings.Get("Item_Favorite"));
            if (IsBroken)
                parts.Add(Strings.Get("Item_BrokenLink"));
            if (IsWaiting)
                parts.Add(Strings.Get("Item_WaitingBadge.Text"));
            return string.Join(", ", parts);
        }
    }

    public string Glyph => _item.Type == ItemTypes.Url ? LinkGlyph : FolderGlyph;

    private const string LinkGlyph = "\uE71B";
    private const string FolderGlyph = "\uE8B7";

    /// <summary>What the screen reader says of the row after its name: what it is, its category and its address.</summary>
    public string Details =>
        string.Join(
            ", ",
            Strings.Get(_item.Type == ItemTypes.Url ? "Item_TypeUrl" : "Item_TypePath"),
            CategoryName,
            Value
        );

    private (string, string) _shown;

    public ItemViewModel(Item item, string? categoryName, bool isWaiting)
    {
        _item = item;
        CategoryName = categoryName ?? Strings.Get("Item_NoCategory");
        IsWaiting = isWaiting;
        _shown = Shown();
    }

    /// <summary>
    /// Points the row at the latest copy of its item so it refreshes in place instead of being
    /// rebuilt. Notifies only when what the row shows or reads aloud changed, so an unchanged row
    /// stays silent for the screen reader.
    /// </summary>
    public void UpdateSource(Item item, string? categoryName, bool isWaiting)
    {
        _item = item;
        CategoryName = categoryName ?? Strings.Get("Item_NoCategory");
        IsWaiting = isWaiting;
        var shown = Shown();
        if (shown == _shown)
            return;
        _shown = shown;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    private (string, string) Shown() => (AccessibleName, Details);

    public override string ToString() => AccessibleName;
}
