using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Biostox.Application.Catalogs;
using Biostox.Application.Ingestion;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Ingestion;

/// <summary>
/// The bio.tools registry (source key <c>biotools</c>) for Catalogs. Each run sweeps the registry in
/// name order, <see cref="PageSize"/> tools a page, and maps each tool deterministically (<see cref="BioToolsRecords"/>); the
/// cursor is the next page, and a finished sweep starts again from the first page after <see cref="Interval"/>.
/// Pagination is built here, never taken from the response, so a page can't send the client elsewhere.
/// </summary>
public sealed partial class BioToolsAdapter(SourceClient http, IOptions<IngestionOptions> options, BioToolsVocabulary vocabulary, TimeProvider clock)
    : ISourceAdapter
{
    public const string Label = "bio.tools";
    public const int MaxPage = 100_000;

    /// <summary>The most tools bio.tools returns at once.</summary>
    public const int PageSize = 100;

    public static readonly TimeSpan Interval = TimeSpan.FromDays(7);

    public string Key => BioToolsRecords.SourceKey;

    public async Task<SourcePage> FetchAsync(SourceCursor cursor, CancellationToken cancellationToken)
    {
        var source = options.Value.Sources.BioTools;
        var page = cursor.Value is { } value && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= MaxPage
            ? n
            : 1;
        var url = $"{source.BaseUrl.TrimEnd('/')}/t?format=json&page={page}&per_page={PageSize}&sort=name&ord=asc";
        var body = await http.GetAsync(Key, Label, url, "application/json", cancellationToken);
        return Parse(body, page, PageSize, clock.GetUtcNow());
    }

    public SourcePage Parse(string body, int page, int pageSize, DateTimeOffset now)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 64 });
        }
        catch (JsonException e)
        {
            throw new SourceFetchException("invalid-response", $"{Label} answered with something other than JSON.", inner: e);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("list", out var list) || list.ValueKind != JsonValueKind.Array)
                throw new SourceFetchException("invalid-response", $"{Label} answered without a list of tools.");
            if (list.GetArrayLength() > pageSize)
                throw new SourceFetchException("invalid-response", $"{Label} answered with more tools than a page holds.");

            // One record that can't be read is skipped and counted; it never fails the page.
            var entries = new List<CatalogDraft>(list.GetArrayLength());
            var skipped = 0;
            foreach (var tool in list.EnumerateArray())
            {
                try
                {
                    if (BioToolsRecords.Map(tool, vocabulary, now) is { } entry)
                        entries.Add(entry);
                }
                catch (Exception e) when (e is not SourceFetchException)
                {
                    skipped++;
                }
            }
            entries = entries.DistinctBy(d => d.Id).ToList();
            if (root.TryGetProperty("next", out var next) && next.ValueKind == JsonValueKind.String)
            {
                var match = NextPage().Match(next.GetString()!);
                if (!match.Success || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var following)
                    || following != page + 1 || following > MaxPage)
                    throw new SourceFetchException("invalid-response", $"{Label} answered with an unexpected next page.");
                return new SourcePage([], new SourceCursor(following.ToString(CultureInfo.InvariantCulture)), Done: false, skipped) { Entries = entries };
            }
            return new SourcePage([], null, Done: true, skipped) { Entries = entries };
        }
    }

    [GeneratedRegex(@"^\?(?:.*&)?page=([0-9]{1,6})(?:&.*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex NextPage();
}
