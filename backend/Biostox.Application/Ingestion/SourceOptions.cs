using System.Text.RegularExpressions;

namespace Biostox.Application.Ingestion;

/// <summary>
/// What every source under <c>Ingestion:Sources</c> has; the classes below add what one source needs. How often a source
/// is asked, how far back it starts and how much it reads at a time are constants of its adapter.
/// </summary>
public class SourceOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>The API root, for tests that have a stub server.</summary>
    public string BaseUrl { get; set; } = "";

    /// <summary>What is wrong with these settings, each naming its key under <paramref name="prefix"/>.</summary>
    internal virtual IEnumerable<string> Errors(string prefix)
    {
        if (!IsHttpUrl(BaseUrl))
            yield return $"{prefix}:BaseUrl must be an absolute http(s) URL.";
    }

    /// <summary>
    /// An absolute http(s) URL without credentials. Whether its address may be reached is checked on each fetch
    /// (<c>OutboundHttp</c>), so a refused address shows as the source's error, not as a startup failure.
    /// </summary>
    internal static bool IsHttpUrl(string? url) =>
        url is { Length: <= 2000 } && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.UserInfo.Length == 0 && uri.Host.Length > 0;
}

public sealed partial class SecSourceOptions : SourceOptions
{
    public const int MaxUserAgentLength = 200;

    /// <summary>
    /// Who the requests come from, as SEC's fair access policy asks of automated clients: the operator's name and a
    /// contact address (<c>Example Labs admin@example.org</c>). Empty, the default, keeps the source off; startup never needs it.
    /// </summary>
    public string UserAgent { get; set; } = "";

    /// <summary>EDGAR's full-text search, for the filings that state when the FDA is to decide. Set by tests, like <see cref="SourceOptions.BaseUrl"/>.</summary>
    public string SearchUrl { get; set; } = "https://efts.sec.gov/LATEST/search-index";

    /// <summary>Where the filings themselves are.</summary>
    public string ArchiveUrl { get; set; } = "https://www.sec.gov/Archives/edgar/data";

    /// <summary>The source runs: it is enabled and the operator has named itself.</summary>
    public bool Active => Enabled && !string.IsNullOrWhiteSpace(UserAgent);

    /// <summary>Printable ASCII with a contact address in it: an organization name and an email, as SEC's examples show.</summary>
    public static bool IsUserAgent(string? value) =>
        value is { Length: > 0 and <= MaxUserAgentLength } && value.All(c => c is >= ' ' and <= '~') && Contact().IsMatch(value);

    [GeneratedRegex(@"[^\s@]+@[^\s@]+\.[^\s@]+")]
    private static partial Regex Contact();

    internal override IEnumerable<string> Errors(string prefix)
    {
        foreach (var error in base.Errors(prefix))
            yield return error;
        if (!string.IsNullOrWhiteSpace(UserAgent) && !IsUserAgent(UserAgent))
            yield return $"{prefix}:UserAgent must name the operator and a contact email (\"Example Labs admin@example.org\"), " +
                         $"in at most {MaxUserAgentLength} printable ASCII characters; leave it empty to keep SEC filings off.";
        foreach (var (name, url) in new[] { (nameof(SearchUrl), SearchUrl), (nameof(ArchiveUrl), ArchiveUrl) })
            if (!IsHttpUrl(url))
                yield return $"{prefix}:{name} must be an absolute http(s) URL.";
    }
}

public sealed partial class PubMedSourceOptions : SourceOptions
{
    public const int MaxEmailLength = 200;

    /// <summary>
    /// A contact address E-utilities requests carry (<c>email</c>, with <c>tool=biostox</c>), as NCBI asks of its
    /// clients so it can reach the operator before blocking one. Optional; empty sends none.
    /// </summary>
    public string Email { get; set; } = "";

    public static bool IsEmail(string? value) =>
        value is { Length: > 0 and <= MaxEmailLength } && value.All(c => c is > ' ' and <= '~') && Address().IsMatch(value);

    [GeneratedRegex(@"^[^@]+@[^@]+\.[^@.]+$")]
    private static partial Regex Address();

    internal override IEnumerable<string> Errors(string prefix)
    {
        foreach (var error in base.Errors(prefix))
            yield return error;
        if (!string.IsNullOrWhiteSpace(Email) && !IsEmail(Email))
            yield return $"{prefix}:Email must be one email address of at most {MaxEmailLength} printable ASCII characters, or empty.";
    }
}
