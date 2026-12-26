using System.Text.Json.Serialization;

namespace Biostox.Domain.Intelligence;

/// <summary>
/// Explore's filters, the one shape requests, tools, saved views and Ask's context use. All optional; they AND
/// together. <see cref="Since"/> is <c>30d</c>, <c>90d</c>, <c>1y</c>, a calendar
/// quarter (<c>2026q3</c>) or <c>all</c> (when omitted). A development of any
/// of the <see cref="Domains"/> and any of the <see cref="Kinds"/> (<c>ClinicalStudy</c>, <c>Approval</c>, ...) matches.
/// <see cref="Study"/> narrows clinical studies (<c>Phase3</c>, <c>Company</c>, <c>Oncology</c>, ...): any within one
/// group, all across groups. <see cref="With"/> is a second subject that a development must name besides <see cref="Subject"/>.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record ExploreFilters(
    string? Structure = null,
    string? Q = null,
    IReadOnlyList<string>? Domains = null,
    string? Company = null,
    string? Subject = null,
    string? Place = null,
    string? Since = null,
    IReadOnlyList<string>? Kinds = null,
    IReadOnlyList<string>? Study = null,
    string? With = null);
