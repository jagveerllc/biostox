using Biostox.Application.Explore.Names;
using FluentValidation;
using Jagveer.Platform.Contracts;
using Jagveer.Platform.Runtime.Accounts;
using MediatR;
using Microsoft.Extensions.Options;

namespace Biostox.Application.Catalogs;

/// <summary>The private console and local curator UI are mutually exclusive.</summary>
public sealed class AdministrationOptions
{
    public bool Enabled { get; set; }
    public string SigningKey { get; set; } = "";
    public string[] Subjects { get; set; } = [];
}

public sealed class AdministrationOptionsValidator : IValidateOptions<AdministrationOptions>
{
    public ValidateOptionsResult Validate(string? name, AdministrationOptions options)
    {
        if (!options.Enabled) return ValidateOptionsResult.Success;
        if (options.Subjects is not { Length: > 0 and <= CatalogsOptions.MaxCurators } ||
            options.Subjects.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 255 || s != s.Trim() || s.Any(char.IsControl)) ||
            options.Subjects.Distinct().Count() != options.Subjects.Length)
            return ValidateOptionsResult.Fail("Administration:Subjects needs a list of distinct curator subjects.");
        if (!Convert.TryFromBase64String(options.SigningKey, new byte[64], out var count) || count < 32)
            return ValidateOptionsResult.Fail("Administration:SigningKey must encode 32 to 64 random bytes as Base64.");
        return ValidateOptionsResult.Success;
    }
}

public sealed class CurationAccess(IOptions<AdministrationOptions> options, IDeletedAccounts deleted, CatalogAccess access)
{
    public async Task Require(string subject, string capability, CancellationToken ct)
    {
        if (!options.Value.Enabled || !options.Value.Subjects.Contains(subject, StringComparer.Ordinal)
            || await deleted.ContainsAsync(subject, ct))
            throw new RuleException(403, "This curator is unavailable.");
        await access.RequireCuratorAsync(subject, capability, ct);
    }
}

public sealed record CurationItem(string Id, string Revision, Dictionary<string, string> Values, string[] Actions);
public sealed record CurationPage(string Subject, string Resource, string? Query, string? Cursor, string? View = null) : IRequest<ListPage<CurationItem>>;
public sealed record ApplyCuration(string Subject, string Resource, string Action, string ItemId, string Revision,
    string Reason, Guid RequestId, Dictionary<string, string>? Values) : IRequest<string>
{
    /// <summary>What turns something down or takes it away needs a reason. Anything else may have one.</summary>
    public static bool NeedsReason(string action) => action is "reject" or "hide";
}

public interface ICurationStore
{
    Task<ListPage<CurationItem>> ListAsync(CurationPage request, CancellationToken ct);

    /// <summary>Check revision and action under the target lock. Save receipt and apply the normal command atomically.</summary>
    Task<string> ApplyAsync(ApplyCuration request, Func<Task> edit, CancellationToken ct);
}

public sealed class CurationPageValidator : AbstractValidator<CurationPage>
{
    public CurationPageValidator()
    {
        RuleFor(r => r.Resource).Must(r => r is "suggestions" or "catalog" or "matches");
        RuleFor(r => r.Query).MaximumLength(100).Must(q => q == null || !q.Any(char.IsControl));
        RuleFor(r => r.Cursor).MaximumLength(512);
        RuleFor(r => r.View).Must((r, view) => view == null ||
            (r.Resource == "catalog" ? view is "visible" or "hidden" : view is "waiting" or "decided"));
    }
}

public sealed class CurationPageHandler(CurationAccess access, ICurationStore store) : IRequestHandler<CurationPage, ListPage<CurationItem>>
{
    public async Task<ListPage<CurationItem>> Handle(CurationPage request, CancellationToken ct)
    {
        await access.Require(request.Subject, request.Resource + ".read", ct);
        return await store.ListAsync(request, ct);
    }
}

public sealed class ApplyCurationValidator : AbstractValidator<ApplyCuration>
{
    public ApplyCurationValidator()
    {
        RuleFor(r => r.RequestId).NotEmpty();
        RuleFor(r => r.ItemId).NotEmpty().MaximumLength(128);
        RuleFor(r => r.Revision).NotEmpty().MaximumLength(128);
        RuleFor(r => r.Reason).MaximumLength(500).Must(SuggestionText.Paragraphs);
        RuleFor(r => r.Reason).NotEmpty().When(r => ApplyCuration.NeedsReason(r.Action));
        RuleFor(r => r.Values).Must((r, fields) =>
        {
            if (r.Resource != "suggestions" || r.Action != "approve") return fields == null;
            return fields is { Count: 6 } && fields.All(f => f.Value != null && f.Value.Length <= (f.Key switch
            {
                "catalogId" => 60, "tags" => 340, "name" or "organization" => 200,
                "description" => 2000, "license" => 1200, _ => -1
            })) && new[] { "catalogId", "tags", "name", "description" }.All(k => !string.IsNullOrWhiteSpace(fields[k]));
        }).WithMessage("Supply exactly the editable review fields.");
    }
}

public sealed class ApplyCurationHandler(CurationAccess access, ICurationStore store, ISender sender)
    : IRequestHandler<ApplyCuration, string>
{
    public async Task<string> Handle(ApplyCuration request, CancellationToken ct)
    {
        await access.Require(request.Subject, request.Resource + "." + request.Action, ct);
        return await store.ApplyAsync(request, () => Apply(request, ct), ct);
    }

    private async Task Apply(ApplyCuration r, CancellationToken ct)
    {
        // All existing domain validation (including licensing, duplicates, restricted names and tags)
        // still runs through the same handlers as local curation.
        switch (r.Resource, r.Action)
        {
            case ("suggestions", "approve"):
                var f = r.Values!;
                await sender.Send(new ApproveCatalogSuggestion(r.Subject, Guid.Parse(r.ItemId), f["catalogId"].Trim(),
                    f["tags"].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    f["name"], f["description"], f["organization"], f["license"]), ct);
                break;
            case ("suggestions", "reject"):
                await sender.Send(new RejectCatalogSuggestion(r.Subject, Guid.Parse(r.ItemId), r.Reason), ct);
                break;
            case ("catalog", "hide" or "restore"):
                await sender.Send(new SetCatalogItemHidden(r.Subject, r.ItemId, r.Action == "hide"), ct);
                break;
            case ("matches", "approve" or "reject"):
                await sender.Send(new DecideSubjectName(r.Subject, Guid.Parse(r.ItemId), r.Action == "approve"), ct);
                break;
            default:
                throw new RuleException(404, "Curation action unavailable.");
        }
    }
}
