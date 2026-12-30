using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Biostox.Application.Catalogs;
using MediatR;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Biostox.Api.Endpoints;

/// <summary>Accept only short-lived, instance-bound provider requests on the private network.</summary>
internal static class AdministrationEndpoints
{
    private const int MaxBody = 32 * 1024;
    private sealed record Permission(string Capability);
    private sealed record Actor(string Subject, string Capability, string? Request, string? Body);
    // The shared domain handlers may run inside a signed provider request. A local command
    // carrying the same subject, including a call from another in-process entry point, cannot.
    internal sealed class DelegatedCurators(IHttpContextAccessor http, AdministrationOptions options) : ICatalogCurators
    {
        public bool IsCurator(string? sub, string? capability = null) =>
            !string.IsNullOrEmpty(sub) && http.HttpContext?.Features.Get<Actor>() is { } actor &&
            actor.Subject == sub && actor.Capability == capability && options.Subjects.Contains(sub, StringComparer.Ordinal);
    }

    private sealed record Change(string ItemId, string Revision, string Reason, Guid RequestId,
        Dictionary<string, string>? Values = null);
    private sealed record Column(string Key, string Label);
    private sealed record Field(string Key, string Label, string Type, bool Required, int MaxLength);
    private sealed record Operation(string Id, string Label, string Description, Field[]? Fields = null, string? Kind = null)
    {
        public bool RequiresReason => ApplyCuration.NeedsReason(Id);
    }
    private sealed record View(string Id, string Label, bool? Queue = null);
    // The views (tabs), which of them waits for an operator, and the kind of an action only arrange what the console shows. They grant nothing.
    private sealed record Resource(string Id, string Label, string Description, Column[] Columns, Operation[] Actions, View[] Views);
    private static readonly View[] Decisions = [new("waiting", "Waiting", true), new("decided", "Decided")];

    private static readonly JsonSerializerOptions Wire = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false, PropertyNameCaseInsensitive = false, MaxDepth = 8,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true
    };

    private static Resource[] Tools() =>
    [
        new("suggestions", "Tool suggestions", "Review submissions without identifying the person or workspace. Search by title.",
            [new("name", "Tool"), new("status", "Status"), new("catalogId", "Catalog"), new("website", "Website"),
             new("description", "Description"), new("received", "Received"), new("note", "Review note"), new("item", "Published entry")],
            [new("approve", "Edit and approve", "Publish the reviewed entry. Choose ml-models, open-source-software, commercial-software, instruments, companies or datasets. Open-source software requires a licence.",
                [new("name", "Tool name", "text", true, 200), new("catalogId", "Catalog ID", "text", true, 60),
                 new("description", "Description", "textarea", true, 2000),
                 new("tags", "Tags, separated by commas", "text", true, 340),
                 new("organization", "Organization", "text", false, 200), new("license", "Licence", "text", false, 1200)], "approve"),
             new("reject", "Reject", "Decline this suggestion and retain the reason as the review note.", Kind: "reject")], Decisions),
        new("catalog", "Catalog visibility", "Hide an entry from the catalogs of every workspace, or show it again. Search by name or entry ID.",
            [new("name", "Tool"), new("visibility", "Visibility"), new("origin", "Source"), new("website", "Website"),
             new("organization", "Organization"), new("description", "Description"), new("license", "Licence")],
            [new("hide", "Hide", "Remove this entry from workspace catalogs.", Kind: "remove"),
             new("restore", "Restore", "Show this entry in workspace catalogs again.")],
            [new("visible", "In the catalogs"), new("hidden", "Hidden")]),
        new("matches", "Name matches", "Review suggested drug and condition names. Search by original name.",
            [new("name", "Source name"), new("subject", "Proposed match"), new("status", "Decision"), new("kind", "Type"),
             new("reason", "Suggested rationale"), new("model", "Model")],
            [new("approve", "Approve match", "Use this match on the next update.", Kind: "approve"),
             new("reject", "Reject match", "Exclude this match on the next update.", Kind: "reject")], Decisions)
    ];

    internal static byte[] Manifest(string instanceId) =>
        JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, InstanceId = instanceId, Resources = Tools() }, Wire);

    public static void UseAdministration(this WebApplication app, string instanceId)
    {
        var options = app.Services.GetRequiredService<IOptions<AdministrationOptions>>().Value;
        var manifest = Manifest(instanceId);
        var digest = Convert.ToHexStringLower(SHA256.HashData(manifest));
        var group = app.MapGroup("/internal/administration/v1").ExcludeFromDescription();
        group.MapGet("/manifest", async (HttpContext context, CurationAccess access, CancellationToken ct) =>
        {
            await access.Require(context.Features.GetRequiredFeature<Actor>().Subject, "manifest", ct);
            return Results.Bytes(manifest, "application/json");
        }).WithMetadata(new Permission("manifest"));
        foreach (var resource in Tools())
        {
            var route = "/resources/" + resource.Id;
            group.MapGet(route, async (HttpContext context, string? q, string? cursor, string? view, ISender sender, CancellationToken ct) =>
            {
                var actor = context.Features.GetRequiredFeature<Actor>();
                var page = await sender.Send(new CurationPage(actor.Subject, resource.Id, q, cursor, view), ct);
                return Results.Json(page, JsonSerializerOptions.Web);
            }).WithMetadata(new Permission(resource.Id + ".read"));
            foreach (var action in resource.Actions)
                group.MapPost(route + "/actions/" + action.Id, (HttpContext context, ISender sender, CancellationToken ct) =>
                    ChangeAsync(context, sender, resource.Id, action.Id, ct))
                    .WithMetadata(new Permission(resource.Id + "." + action.Id));
        }

        var handler = new JsonWebTokenHandler { MaximumTokenSizeInBytes = 8192 };
        var validation = new TokenValidationParameters
        {
            ValidIssuer = "administration", ValidAudience = "administration:" + instanceId,
            ValidateIssuerSigningKey = true, RequireSignedTokens = true, IgnoreTrailingSlashWhenValidatingAudience = false,
            IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(options.SigningKey)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256], ValidateIssuer = true, ValidateAudience = true,
            ValidateLifetime = true, RequireExpirationTime = true, ClockSkew = TimeSpan.FromSeconds(5)
        };
        // Consume the service credential before Accounts authentication. It never becomes a user session.
        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint()?.Metadata.GetMetadata<Permission>() is { } permission)
            {
                context.Response.Headers.CacheControl = "private, no-store";
                var headers = context.Request.Headers;
                if (headers.ContainsKey("Origin") || headers.ContainsKey("Sec-Fetch-Site") ||
                    !AuthenticationHeaderValue.TryParse(headers.Authorization, out var auth) ||
                    !auth.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) ||
                    auth.Parameter is not { Length: > 0 } raw ||
                    await handler.ValidateTokenAsync(raw, validation) is not { IsValid: true, SecurityToken: JsonWebToken token } ||
                    token.IsEncrypted || !token.Audiences.SequenceEqual([validation.ValidAudience]) ||
                    token.Azp != "administration" || token.IssuedAt != token.ValidFrom ||
                    token.ValidTo - token.IssuedAt != TimeSpan.FromSeconds(45) ||
                    !Guid.TryParseExact(token.Id, "D", out var nonce) || nonce == Guid.Empty ||
                    !token.TryGetPayloadValue<string>("instance", out var instance) || instance != instanceId)
                    throw new RuleException(401, "Private service credential required.");
                if (!token.TryGetPayloadValue<string>("capability", out var grant) || grant != permission.Capability ||
                    grant != "manifest" && (!token.TryGetPayloadValue<string>("manifest_sha256", out var pin) || pin != digest))
                    throw new RuleException(403, "Curation request denied.");
                token.TryGetPayloadValue<string>("request_id", out var id);
                token.TryGetPayloadValue<string>("body_sha256", out var body);
                context.Features.Set(new Actor(token.Subject, permission.Capability, id, body));
                headers.Remove("Authorization");
            }
            await next(context);
        });
    }

    private static async Task<IResult> ChangeAsync(HttpContext context, ISender sender, string resource, string action, CancellationToken ct)
    {
        var actor = context.Features.GetRequiredFeature<Actor>();
        if (!context.Request.HasJsonContentType() || context.Request.ContentLength > MaxBody)
            throw new RuleException(400, "Expected a JSON change up to 32 KiB.");
        var bytes = new byte[MaxBody + 1];
        var length = await context.Request.Body.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, ct);
        if (length > MaxBody || actor.Body != Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan(0, length))))
            throw new RuleException(403, "Invalid signed change.");
        Change? change;
        try { change = JsonSerializer.Deserialize<Change>(bytes.AsSpan(0, length), Wire); }
        catch (JsonException) { change = null; }
        if (change == null) throw new RuleException(400, "Expected a valid curation change.");
        if (actor.Request != change.RequestId.ToString("D")) throw new RuleException(403, "Invalid signed request ID.");
        var revision = await sender.Send(new ApplyCuration(actor.Subject, resource, action, change.ItemId, change.Revision,
            change.Reason, change.RequestId, change.Values), ct);
        return Results.Json(new { change.RequestId, Status = "applied", Message = "Curation decision recorded.", Revision = revision }, Wire);
    }
}
