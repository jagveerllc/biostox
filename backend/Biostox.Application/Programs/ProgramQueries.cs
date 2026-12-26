using Biostox.Application.Explore;
using Biostox.Application.Markets;
using Biostox.Application.Workspaces;
using FluentValidation;
using MediatR;

namespace Biostox.Application.Programs;

public sealed record ProgramSummary(string Id, string Name, string Category, IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Applications, IReadOnlyList<string> Organizations, int EvidenceCount);
public sealed record ProgramOrganization(string Name, string Role, OrganizationIdentity? Identity);
public sealed record ProgramEvidence(string Role, string Application, string? Date, string Title, string Publisher, string Url,
    string? DevelopmentId, IReadOnlyList<ProgramOrganization> Parties, PipelineStudyView? Study = null, string? OpenAlexId = null);
public sealed record ProgramDetail(ProgramSummary Program, DateOnly ReviewedOn, IReadOnlyList<ProgramReference> References,
    IReadOnlyList<ProgramEvidence> Timeline);
public interface IProgramReader
{
    Task<IReadOnlyList<ProgramDetail>> ReadAsync(IReadOnlyList<ProgramDefinition> definitions, CancellationToken ct);
}

public sealed record ListPrograms(string Sub, string Slug) : IRequest<IReadOnlyList<ProgramSummary>>;
public sealed record GetProgram(string Sub, string Slug, string Id) : IRequest<ProgramDetail>;

public sealed class ListProgramsValidator : AbstractValidator<ListPrograms>
{
    public ListProgramsValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
    }
}

public sealed class GetProgramValidator : AbstractValidator<GetProgram>
{
    public GetProgramValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
        RuleFor(q => q.Id).NotNull();
    }
}

public sealed class ProgramHandlers(WorkspaceAccess access, IProgramReader reader)
    : IRequestHandler<ListPrograms, IReadOnlyList<ProgramSummary>>, IRequestHandler<GetProgram, ProgramDetail>
{
    public async Task<IReadOnlyList<ProgramSummary>> Handle(ListPrograms request, CancellationToken ct)
    {
        await access.RequireAsync(request.Sub, request.Slug, ct);
        return (await reader.ReadAsync(ProgramRegistry.All, ct)).Select(d => d.Program).ToList();
    }

    public async Task<ProgramDetail> Handle(GetProgram request, CancellationToken ct)
    {
        await access.RequireAsync(request.Sub, request.Slug, ct);
        if (ProgramRegistry.Find(request.Id) is not { } program)
            throw new RuleException(404, "Program not found");
        return (await reader.ReadAsync([program], ct)).Single();
    }
}
