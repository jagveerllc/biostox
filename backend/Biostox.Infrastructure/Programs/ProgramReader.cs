using System.Globalization;
using Biostox.Application.Explore.Seed;
using Biostox.Application.Markets;
using Biostox.Application.Programs;
using Biostox.Domain.Intelligence;
using Biostox.Infrastructure.Intelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Biostox.Infrastructure.Programs;

public static class ProgramServices
{
    public static IServiceCollection AddPrograms(this IServiceCollection services) =>
        services.AddScoped<IProgramReader, ProgramReader>();
}

/// <summary>
/// The set of reviewed IDs bounds these SQL queries. Live rows take precedence over reviewed citations.
/// A citation without a local record links to its primary source only, never to a dead development route.
/// </summary>
public sealed class ProgramReader(IntelligenceDbContext db, SeedCollection seed) : IProgramReader
{
    public async Task<IReadOnlyList<ProgramDetail>> ReadAsync(IReadOnlyList<ProgramDefinition> definitions, CancellationToken ct)
    {
        var ids = definitions.SelectMany(ProgramRegistry.RecordIds).Distinct().ToArray();
        var records = await db.Developments.AsNoTracking().Where(d => ids.Contains(d.Id))
            .Select(d => new { d.Id, d.Title, d.EventDate, d.Url, d.Publisher, d.Kind, d.Facts })
            .ToDictionaryAsync(d => d.Id, ct);
        var parties = (await (from link in db.DevelopmentSubjects
                             join subject in db.Subjects on link.SubjectId equals subject.Id
                             where ids.Contains(link.DevelopmentId) && subject.Kind == SubjectKind.Organization
                             orderby link.Relation, subject.Label
                             select new { link.DevelopmentId, link.Relation, subject.Label }).ToListAsync(ct))
            .ToLookup(row => row.DevelopmentId, row => new ProgramParty(row.Label, row.Relation));
        var articles = (await (from d in db.Developments
                               where ids.Contains(d.Id)
                               from article in db.StudyPublications.Where(p => p.DevelopmentId == d.Id)
                                   .OrderByDescending(p => p.PublishedOn).ThenBy(p => p.Pmid).Take(50)
                               select article).AsNoTracking().ToListAsync(ct)).ToLookup(p => p.DevelopmentId);

        return definitions.Select(Build).ToList();

        ProgramDetail Build(ProgramDefinition definition)
        {
            var events = new List<ProgramEvidence>();
            var dois = definition.Events.Select(e => e.Source?.Url).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            var pmids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in definition.Events)
            {
                var source = entry.Source;
                string? stored = null;
                PipelineStudyView? study = null;
                if (entry.DevelopmentId is { } id)
                {
                    if (records.TryGetValue(id, out var record))
                    {
                        stored = id;
                        source = new ProgramCitation(record.EventDate, record.Title, record.Publisher, record.Url, parties[id].ToList());
                        if (record.Kind == DevelopmentKind.ClinicalStudy)
                            study = PipelineStudies.View(new FactRecord(id, record.Title, record.EventDate, record.Facts));
                    }
                    else if (source is null && seed.Items.FirstOrDefault(i => i.Id == id) is { } item)
                    {
                        source = new ProgramCitation(DateOnly.ParseExact(item.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                            item.Title, item.Source.Publisher, item.Source.Url, item.Subjects.Where(s => s.Kind == "Organization")
                                .Select(s => new ProgramParty(s.Label, s.Relation)).ToList());
                    }
                    foreach (var article in articles[id])
                    {
                        if (!pmids.Add(article.Pmid) || (article.Doi != null && !dois.Add("https://doi.org/" + article.Doi)))
                            continue;
                        events.Add(new ProgramEvidence("PubMed study link", entry.Application, article.PublishedOn, article.Title,
                            article.Journal ?? "PubMed", $"https://pubmed.ncbi.nlm.nih.gov/{article.Pmid}/", stored, []));
                    }
                }

                if (source is not null)
                    events.Add(new ProgramEvidence(entry.Role, entry.Application, source.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        source.Title, source.Publisher, source.Url, stored, source.Parties
                            .Select(p => new ProgramOrganization(p.Name, p.Role, OrganizationDirectory.Resolve(p.Name))).ToList(), study, source.OpenAlexId));
            }

            var summary = new ProgramSummary(definition.Id, definition.Name, definition.Category, definition.Aliases,
                events.Select(e => e.Application).Distinct().ToList(),
                events.SelectMany(e => e.Parties).Select(p => p.Identity is { Relationship: "spelling" } identity ? identity.Name : p.Name)
                    .Distinct().ToList(), events.Count);
            return new ProgramDetail(summary, ProgramRegistry.ReviewedOn, definition.References ?? [],
                events.OrderByDescending(e => e.Date, StringComparer.Ordinal).ThenBy(e => e.Title, StringComparer.Ordinal).ToList());
        }
    }
}
