namespace LinkManager2.Dialogs;

/// <summary>A tag in a list to choose from, read by its name.</summary>
public sealed record TagEntry(string Id, string Name)
{
    public override string ToString() => Name;
}
