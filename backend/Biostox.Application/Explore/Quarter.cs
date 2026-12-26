using System.Globalization;
using System.Text.RegularExpressions;

namespace Biostox.Application.Explore;

/// <summary>A calendar quarter, written <c>2026q3</c>.</summary>
public sealed partial record Quarter(int Year, int Number)
{
    [GeneratedRegex("^20[0-9]{2}q[1-4]$")]
    private static partial Regex Format();

    public static Quarter Of(DateOnly day) => new(day.Year, (day.Month + 2) / 3);

    /// <returns>Null when <paramref name="text"/> isn't a quarter.</returns>
    public static Quarter? Parse(string? text) => text is not null && Format().IsMatch(text)
        ? new Quarter(int.Parse(text.AsSpan(0, 4), CultureInfo.InvariantCulture), text[^1] - '0')
        : null;

    public DateOnly First => new(Year, Number * 3 - 2, 1);
    public DateOnly Last => First.AddMonths(3).AddDays(-1);
    public Quarter Before => Of(First.AddDays(-1));

    /// <summary>As people write it: <c>Q3 2026</c>.</summary>
    public string Label => string.Create(CultureInfo.InvariantCulture, $"Q{Number} {Year}");

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Year}q{Number}");
}
