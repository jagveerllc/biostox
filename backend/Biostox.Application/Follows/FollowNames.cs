using System.Text.RegularExpressions;
using Biostox.Application.Explore;
using Biostox.Application.Explore.Names;
using Biostox.Application.Programs;
using Biostox.Application.Workspaces;
using Biostox.Domain.Follows;
using Biostox.Domain.Intelligence;
using Biostox.Domain.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Follows;

/// <summary>
/// Follows everything on a list of names: a ClinicalTrials.gov number watches that study, and a ticker, a company's
/// name, a structure, a domain, a program or a name in the records follows it. A name that matches nothing exactly is
/// returned with the closest things that can be followed. Either the whole list is followed or, past the limit
/// (409 <c>follow-limit</c>), none of it. It joins the caller's own list, or with <see cref="Team"/> the team's.
/// </summary>
public sealed record FollowNames(string Sub, string Slug, IReadOnlyList<string> Names, bool Team = false) : IRequest<FollowNamesResult>
{
    public const int MaxNames = 100;
    public const int MaxNameLength = 200;
    public const int Suggestions = 3;

    /// <summary>Looking for close names reads many of them, so only this many unmatched names get suggestions.</summary>
    public const int MaxSuggestedNames = 20;

    /// <summary>A shorter name is part of too many others.</summary>
    public const int MinSuggestedLength = 3;
}

/// <summary>What the list follows now (what was already followed included), and the names that matched nothing.</summary>
public sealed record FollowNamesResult(IReadOnlyList<FollowView> Followed, IReadOnlyList<UnmatchedName> Unmatched);

public sealed record UnmatchedName(string Name, IReadOnlyList<FollowSuggestion> Suggestions);

/// <summary>Something to follow: what <c>POST /follows</c> takes, and its name.</summary>
public sealed record FollowSuggestion(string Kind, string TargetId, string Label);

public sealed class FollowNamesValidator : AbstractValidator<FollowNames>
{
    public FollowNamesValidator()
    {
        RuleFor(c => c.Sub).NotEmpty();
        RuleFor(c => c.Slug).NotEmpty().MaximumLength(120);
        RuleFor(c => c.Names).NotEmpty().WithMessage("Name at least one thing to follow.")
            .Must(n => n.Count <= FollowNames.MaxNames).WithMessage($"Follow at most {FollowNames.MaxNames} names at a time.");
        RuleForEach(c => c.Names).NotEmpty().MaximumLength(FollowNames.MaxNameLength);
    }
}

public sealed partial class FollowNamesHandler(WorkspaceAccess access, IFollowStore store, TimeProvider clock)
    : IRequestHandler<FollowNames, FollowNamesResult>
{
    /// <summary>One name can be a treatment and a condition; the first kind here that has it is followed.</summary>
    private static readonly SubjectKind[] Kinds =
    [
        SubjectKind.Intervention, SubjectKind.Condition, SubjectKind.Product, SubjectKind.Technology,
        SubjectKind.Organization, SubjectKind.Other
    ];

    private static readonly Dictionary<string, FollowSuggestion> Fixed = FixedTargets();

    public async Task<FollowNamesResult> Handle(FollowNames request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireListAsync(request.Sub, request.Slug, request.Team, cancellationToken);
        var names = request.Names.Select(n => n.Trim()).DistinctBy(SubjectKey.Normalize).ToList();
        var targets = await TargetsAsync(names, cancellationToken);

        var (owner, now) = (caller.ListOwner(request.Team), clock.GetUtcNow());
        var follows = targets.Values
            .DistinctBy(t => (t.Kind, t.TargetId))
            .Select(t => Follow.Create(caller.Workspace.Id, owner, t.Kind, t.TargetId, t.Label, now))
            .ToList();
        var followed = await store.AddFollowsAsync(caller.Workspace.Id, owner, follows, cancellationToken);

        var unmatched = names.Where(n => !targets.ContainsKey(n)).ToList();
        var closest = await store.ClosestAsync(
            [.. unmatched.Where(n => n.Length >= FollowNames.MinSuggestedLength && !TrialNumber().IsMatch(n)).Take(FollowNames.MaxSuggestedNames)],
            FollowNames.Suggestions, cancellationToken);
        return new FollowNamesResult(
            [.. followed.Select(FollowView.From)],
            [.. unmatched.Select(n => new UnmatchedName(n, [.. closest[n]]))]);
    }

    /// <summary>What each name that matches something means, in the names' order.</summary>
    private async Task<OrderedDictionary<string, FollowSuggestion>> TargetsAsync(List<string> names, CancellationToken cancellationToken)
    {
        var studies = names.Where(n => TrialNumber().IsMatch(n)).ToDictionary(n => n, n => "ctg-" + n.ToLowerInvariant());
        var titles = await store.TargetsAsync(FollowKind.Development, studies.Values, cancellationToken);
        var companies = await CompaniesAsync(cancellationToken);
        var subjects = await store.TargetsAsync(FollowKind.Subject,
            [.. names.SelectMany(n => Kinds.Select(k => SubjectKey.Id(k, n)))], cancellationToken);
        var known = await store.KnownNamesAsync([.. names.Select(SubjectNameKey.Of)], cancellationToken);

        var targets = new OrderedDictionary<string, FollowSuggestion>();
        foreach (var name in names)
        {
            var target = studies.TryGetValue(name, out var study)
                ? titles.GetValueOrDefault(study)
                : companies(name) ?? Fixed.GetValueOrDefault(SubjectKey.Normalize(name))
                    ?? Kinds.Select(k => subjects.GetValueOrDefault(SubjectKey.Id(k, name))).FirstOrDefault(s => s is not null)
                    ?? known[SubjectNameKey.Of(name)].FirstOrDefault();
            if (target is not null)
                targets.Add(name, target);
        }
        return targets;
    }

    /// <summary>
    /// Finds a listed company by its ticker (as written, so "MET" is the ticker and "met" isn't) or by a name that only
    /// it has, with or without its legal form.
    /// </summary>
    private async Task<Func<string, FollowSuggestion?>> CompaniesAsync(CancellationToken cancellationToken)
    {
        var issuers = await store.IssuersAsync(cancellationToken);
        var bySymbol = issuers.ToDictionary(i => i.Symbol, StringComparer.Ordinal);
        var byName = issuers
            .SelectMany(i => i.Aliases.Append(i.Name).Select(n => (Name: OrganizationDirectory.WithoutLegalForm(n), Issuer: i)).Distinct())
            .ToLookup(p => p.Name, p => p.Issuer, StringComparer.Ordinal);
        return name =>
        {
            var named = byName[OrganizationDirectory.WithoutLegalForm(name)].Take(2).ToList();
            var issuer = bySymbol.GetValueOrDefault(name) ?? (named.Count == 1 ? named[0] : null);
            return issuer is null ? null : new FollowSuggestion(FollowKind.Company, issuer.Symbol, AddFollowHandler.CompanyLabel(issuer.Symbol, issuer.Name));
        };
    }

    private static Dictionary<string, FollowSuggestion> FixedTargets()
    {
        var targets = new Dictionary<string, FollowSuggestion>(StringComparer.Ordinal);
        foreach (var structure in ExploreTaxonomy.Structures)
            targets.TryAdd(SubjectKey.Normalize(structure.Label), new(FollowKind.Structure, structure.Id, structure.Label));
        foreach (var domain in BiotechTaxonomy.Domains)
            targets.TryAdd(SubjectKey.Normalize(domain.Name), new(FollowKind.Domain, domain.Id, domain.Name));
        foreach (var program in ProgramRegistry.All)
            targets.TryAdd(SubjectKey.Normalize(program.Name), new(FollowKind.Program, program.Id, program.Name));
        return targets;
    }

    [GeneratedRegex("^NCT[0-9]{8}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrialNumber();
}
