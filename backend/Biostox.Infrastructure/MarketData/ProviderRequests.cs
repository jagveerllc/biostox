using System.Text.Json;
using Jagveer.Platform.Runtime.Outbound;

namespace Biostox.Infrastructure.MarketData;

/// <summary>
/// A request to a market data provider: in its slot, and through <see cref="OutboundHttp"/>, so that a redirect never takes
/// the key to another site. And the numbers of its answers, of which a missing or an unusable one is 0.
/// </summary>
internal static class ProviderRequests
{
    public const int MaxBytes = 8 * 1024 * 1024;

    /// <summary>For the whole request, the answer included.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <param name="key">The header with the key, and its value.</param>
    /// <exception cref="OutboundException">There is no answer.</exception>
    /// <exception cref="HttpRequestException">The provider refused, with the status it gave.</exception>
    public static async Task<JsonDocument> GetAsync(OutboundHttp http, RequestPacer pacer, string url, KeyValuePair<string, string> key, CancellationToken cancellationToken)
    {
        var answer = await pacer.SendAsync(
            () => http.SendAsync(new OutboundRequest(url) { Headers = [key], MaxBytes = MaxBytes, Timeout = Timeout }, cancellationToken), cancellationToken);
        return answer.IsSuccess
            ? JsonDocument.Parse(answer.Body)
            : throw new HttpRequestException($"{answer.Url.Host} answered {(int)answer.Status}.", null, answer.Status);
    }

    public static decimal Decimal(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) ? number : 0;

    /// <summary>A whole number, also one written as <c>1000.0</c> or <c>1e3</c>.</summary>
    public static long Whole(JsonElement value) => Decimal(value) is var number and >= long.MinValue and <= long.MaxValue ? (long)number : 0;

    public static decimal Decimal(JsonElement element, string property) => element.TryGetProperty(property, out var value) ? Decimal(value) : 0;

    public static long Whole(JsonElement element, string property) => element.TryGetProperty(property, out var value) ? Whole(value) : 0;
}
