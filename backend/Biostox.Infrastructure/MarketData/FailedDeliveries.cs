using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Biostox.Infrastructure.MarketData;

/// <summary>A closing price in one of the SEC's files.</summary>
public sealed record FiledClose(string Symbol, DateOnly Date, decimal Close);

/// <summary>
/// The SEC's files of failed deliveries (https://www.sec.gov/data-research/sec-markets-data/fails-deliver-data), read for the
/// closing prices in them. There are two a month, out two to four weeks after their first day. A security is listed on the days
/// when deliveries of it failed, with its closing price of the day before.
/// </summary>
internal static class FailedDeliveries
{
    /// <summary>The longest file to read, unpacked. The SEC's have 3 MB.</summary>
    internal const int MaxBytes = 32 * 1024 * 1024;

    /// <summary>The first and last day of each file from <paramref name="from"/> to <paramref name="today"/>: half a month.</summary>
    public static IEnumerable<(DateOnly First, DateOnly Last)> Files(DateOnly from, DateOnly today)
    {
        for (var month = new DateOnly(from.Year, from.Month, 1); month <= today; month = month.AddMonths(1))
        {
            if (month.AddDays(13) >= from)
                yield return (month, month.AddDays(13));
            if (month.AddDays(14) <= today)
                yield return (month.AddDays(14), month.AddMonths(1).AddDays(-1));
        }
    }

    public static string Url(DateOnly first) =>
        $"https://www.sec.gov/files/data/fails-deliver-data/cnsfails{first.ToString("yyyyMM", CultureInfo.InvariantCulture)}{(first.Day == 1 ? 'a' : 'b')}.zip";

    /// <summary>
    /// The closing prices of <paramref name="symbols"/>. Those of the file's first day are left out: the day before is in another file.
    /// </summary>
    /// <exception cref="InvalidDataException">It isn't such a file.</exception>
    public static IReadOnlyList<FiledClose> Parse(byte[] zip, IReadOnlySet<string> symbols)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        if (archive.Entries is not [var entry])
            throw new InvalidDataException("The archive should have one file.");
        // What comes out of an entry is never longer than the length it states.
        if (entry.Length > MaxBytes)
            throw new InvalidDataException("The file is too long.");
        using var reader = new StreamReader(entry.Open(), Encoding.Latin1);
        var rows = new List<(string Symbol, DateOnly Settled, decimal Close)>();
        var days = new SortedSet<DateOnly>();
        while (reader.ReadLine() is { } line)
        {
            // SETTLEMENT DATE|CUSIP|SYMBOL|QUANTITY (FAILS)|DESCRIPTION|PRICE, and a price of "." is none.
            var fields = line.Split('|');
            if (fields.Length != 6 || !DateOnly.TryParseExact(fields[0], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var settled))
                continue;
            days.Add(settled);
            if (symbols.Contains(fields[2]) && decimal.TryParse(fields[5], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var close) && close > 0)
                rows.Add((fields[2], settled, close));
        }
        if (days.Count == 0)
            throw new InvalidDataException("The file has no days.");
        var before = days.Skip(1).Zip(days).ToDictionary(d => d.First, d => d.Second);
        return rows.Where(r => before.ContainsKey(r.Settled))
            .Select(r => new FiledClose(r.Symbol, before[r.Settled], r.Close))
            .DistinctBy(r => (r.Symbol, r.Date)).ToList();
    }
}
