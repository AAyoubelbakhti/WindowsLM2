namespace LinkManager2.Settings;

/// <summary>A part of the settings in their list: its page, its name and what is in it, which the screen reader says together.</summary>
public sealed record SettingsSection(Type Page, string Glyph, string Title, string Summary)
{
    public override string ToString() => $"{Title}, {Summary}";
}
