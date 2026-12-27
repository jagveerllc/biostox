using System.Globalization;
using System.IO.Compression;
using System.Net;
using Biostox.Application.Markets;
using Jagveer.Platform.Runtime.Outbound;
using Microsoft.Extensions.Options;

namespace Biostox.Infrastructure.Iex;

/// <summary>
/// Reads IEX's free historical data (https://marketdata.iex.io/equities/pcaps/index.html): everything its TOPS feed said in a day,
/// posted the next morning and kept for five trading days. A file has 4 to 10 GB, so it is read as it arrives and never stored.
/// That is why it uses the client of <see cref="OutboundHttp"/>, public addresses only and no redirects, and not the class itself,
/// which keeps each answer in memory.
/// </summary>
public sealed class IexClient(IHttpClientFactory clients, IOptions<IexOptions> options)
{
    /// <summary>The longest a file may take.</summary>
    public static readonly TimeSpan MaxTime = TimeSpan.FromHours(3);

    /// <summary>The last trade of each of <paramref name="symbols"/> in the regular hours of <paramref name="day"/>, or null when IEX has no file for it (yet).</summary>
    /// <exception cref="HttpRequestException">IEX can't be reached or refuses.</exception>
    /// <exception cref="IOException">The file broke off.</exception>
    /// <exception cref="InvalidDataException">The file isn't what IEX describes, or ends before the market closed.</exception>
    public async Task<IReadOnlyDictionary<string, decimal>?> LastTradesAsync(DateOnly day, IReadOnlySet<string> symbols, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(MaxTime);
        var path = day.ToString("yyyy'/'MM'/'yyyyMMdd", CultureInfo.InvariantCulture);
        using var http = clients.CreateClient(OutboundHttp.ClientName);
        using var response = await http.GetAsync($"{options.Value.BaseUrl.TrimEnd('/')}/equities/pcaps/{path}_IEXTP1_TOPS1.6.pcap.gz",
            HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        await using var file = new GZipStream(await response.Content.ReadAsStreamAsync(deadline.Token), CompressionMode.Decompress);
        return await TopsFile.LastTradesAsync(file, symbols, deadline.Token);
    }
}
