using System.Collections.Generic;

namespace LinkManager2.Dialogs;

/// <summary>How long something shared lasts, as offered in a list.</summary>
internal sealed record LinkExpiry(int? Days, string Label)
{
    /// <summary>The one offered first: a week.</summary>
    public const int DefaultIndex = 2;

    public static IReadOnlyList<LinkExpiry> Offered =>
        [
            new(null, Strings.Get("Dialog_ExpiryNever")),
            new(1, Strings.Get("Dialog_ExpiryOneDay")),
            new(7, Strings.Get("Dialog_ExpirySevenDays")),
            new(30, Strings.Get("Dialog_ExpiryThirtyDays")),
        ];

    public override string ToString() => Label;
}
