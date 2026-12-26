using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Biostox.Tests.TestSupport;

/// <summary>
/// Accounts and its sign-in, in memory. It knows the workspaces each person last got from <see cref="Token"/>, and accepts
/// every reservation and charge.
/// </summary>
public sealed class TestAccounts : HttpMessageHandler
{
    public const string Url = "https://account.example.com";
    public const string PublicUrl = "https://bio.example.com";
    private const string Issuer = "https://login.example.com/realms/example";
    private static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "one" };

    /// <summary>What every installation has to set, besides its database.</summary>
    public static readonly IReadOnlyDictionary<string, string?> Settings = new Dictionary<string, string?>
    {
        ["App:PublicUrl"] = PublicUrl,
        ["Accounts:Url"] = Url,
        ["Accounts:ApiUrl"] = "http://accounts-api:8080",
        ["Accounts:Issuer"] = Issuer,
        ["App:SigningSecret"] = "test-only-0123456789abcdef0123456789",
        ["Accounts:ClientSecret"] = "test-only"
    };

    private readonly ConcurrentDictionary<string, string> _workspaces = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _issued = new();
    private int _reservations;

    /// <summary>The service API doesn't answer.</summary>
    public bool Away { get; set; }

    /// <summary>What a connected assistant may do, and in which workspace. Null: there is no such connection.</summary>
    public (string Scopes, ClaimWorkspace Workspace)? Connection { get; set; }

    /// <summary>What the person bought in the marketplace.</summary>
    public bool Purchased { get; set; } = true;

    /// <summary>What was charged: the reservation and the quantity.</summary>
    public ConcurrentQueue<(string Reservation, decimal Quantity)> Charges { get; } = [];

    public static string Sub(string name) => "user|" + name.ToLowerInvariant();

    /// <summary>
    /// An access token for <paramref name="name"/>. <paramref name="workspaces"/> is its <c>workspaces</c> claim, of any
    /// shape; null leaves the claim out.
    /// </summary>
    public string Token(string name, string? workspaces, DateTimeOffset? issuedAt = null)
    {
        var sub = Sub(name);
        var claims = new Dictionary<string, object> { ["sub"] = sub, ["typ"] = "Bearer", ["azp"] = "biostox", ["name"] = name };
        if (workspaces is not null)
        {
            _workspaces[sub] = workspaces;
            claims["workspaces"] = JsonSerializer.Deserialize<JsonElement>(workspaces);
        }
        // A token tells its age in whole seconds, and an older list is ignored. A person's next token is always newer than
        // the last one and than what an API key's use asked since.
        var now = DateTimeOffset.UtcNow;
        var at = (issuedAt ?? _issued.AddOrUpdate(sub, now, (_, last) => (last > now ? last : now).AddSeconds(1))).UtcDateTime;
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = "biostox", IssuedAt = at, NotBefore = at.AddMinutes(-5), Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256), Claims = claims
        });
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        switch (path)
        {
            case "/realms/example/.well-known/openid-configuration":
                return Ok(new { issuer = Issuer, jwks_uri = Issuer + "/certs", token_endpoint = Issuer + "/token" });
            case "/realms/example/certs":
                var key = SigningKey.Rsa.ExportParameters(false);
                var (n, e) = (Base64UrlEncoder.Encode(key.Modulus), Base64UrlEncoder.Encode(key.Exponent));
                return Ok(new { keys = new[] { new { kty = "RSA", use = "sig", alg = "RS256", kid = SigningKey.KeyId, n, e } } });
            case "/realms/example/token":
                return Ok(new { access_token = "service", expires_in = 300, token_type = "Bearer" });
        }

        request.Headers.Authorization!.ToString().Should().Be("Bearer service");
        if (Away)
            return new(HttpStatusCode.ServiceUnavailable);
        var body = request.Content is null ? default : await request.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        switch (path.Split('/')[1..])
        {
            case ["v1", "accounts", var escaped, "workspaces"]:
                var sub = Uri.UnescapeDataString(escaped);
                return Ok(new { sub, workspaces = JsonSerializer.Deserialize<JsonElement>(_workspaces.GetValueOrDefault(sub, "[]")) });
            case ["v1", "usage", "reservations"]:
                return Ok(new
                {
                    reservationId = $"res_{Interlocked.Increment(ref _reservations)}", expiresAt = DateTimeOffset.UtcNow.AddMinutes(15)
                });
            case ["v1", "usage", "reservations", var id, "commit"]:
                Charges.Enqueue((id, body.GetProperty("quantity").GetDecimal()));
                return Ok(new { chargedUsd = "0" });
            case ["v1", "usage", "reservations", _, "release"]:
                return new(HttpStatusCode.NoContent);
            case ["v1", "bug-reports"]:
                return Ok(new { open = false });
            case ["v1", "commerce", "access"]:
                return Ok(new { granted = Purchased });
            case ["v1", "oauth", "introspect"] when Connection is var (scopes, workspace):
                return Ok(new
                {
                    active = true, sub = Sub("Ada"), aud = body.GetProperty("resource").GetString(), scope = scopes, client_id = "test-agent",
                    connection_id = "conn-abc", exp = DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds(),
                    workspace = JsonSerializer.Deserialize<JsonElement>(ClaimWorkspace.Claim(workspace))[0]
                });
            case ["v1", "oauth", "introspect"]:
                return Ok(new { active = false });
            default:
                throw new InvalidOperationException($"Accounts has no answer for {request.Method} {request.RequestUri}");
        }
    }

    private static HttpResponseMessage Ok(object reply) => new(HttpStatusCode.OK) { Content = JsonContent.Create(reply) };
}
