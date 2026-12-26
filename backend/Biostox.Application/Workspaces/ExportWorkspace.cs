using System.IO.Compression;
using Biostox.Application.Follows;
using Biostox.Application.Notes;
using Biostox.Application.Tools;
using Biostox.Domain.Workspaces;
using FluentValidation;
using Jagveer.Platform.Contracts.Formats;
using Jagveer.Platform.Runtime.Accounts;
using Jagveer.Platform.Runtime.Workspaces;
using MediatR;

namespace Biostox.Application.Workspaces;

/// <summary>
/// A copy of what the workspace keeps, for its Owners and Admins: a ZIP with a CSV file for each kind of thing. It is complete
/// before it is answered, so what goes wrong is an ordinary problem and not half a file.
/// </summary>
public sealed record ExportWorkspace(string Sub, string Slug) : IRequest<Stream>;

public sealed class ExportWorkspaceValidator : AbstractValidator<ExportWorkspace>
{
    public ExportWorkspaceValidator()
    {
        RuleFor(q => q.Sub).NotEmpty();
        RuleFor(q => q.Slug).NotEmpty().MaximumLength(120);
    }
}

public sealed class ExportWorkspaceHandler(WorkspaceAccess access, IWorkspaceStore people, INoteStore notes, IFollowStore follows, AppInstance app)
    : IRequestHandler<ExportWorkspace, Stream>
{
    private const string Readme = """
        What this workspace keeps.

        records.csv   Records that have a note, a tag or somebody who looks after them
        notes.csv     The notes on them, with who wrote each
        views.csv     Saved views, with their filters as JSON
        follows.csv   What the team follows, and what you follow yourself in this workspace

        The files refer to each other by ID. Times are in UTC. Text that a spreadsheet would run as a formula starts with an
        apostrophe. What others follow for themselves, questions to Ask, feeds, API keys, the settings for briefings and the tools
        that people suggested for Catalogs are not in this copy.
        """;

    public async Task<Stream> Handle(ExportWorkspace request, CancellationToken cancellationToken)
    {
        var caller = await access.RequireAsync(request.Sub, request.Slug, WorkspacePermission.Manage, cancellationToken);
        var file = CreateFile();
        try
        {
            await using var output = new ArchiveOutput(file);
            await WriteAsync(output, caller, cancellationToken);
            file.Position = 0;
            return file;
        }
        catch
        {
            await file.DisposeAsync();
            throw;
        }
    }

    internal static FileStream CreateFile()
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose
        };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), options);
    }

    private async Task WriteAsync(Stream file, WorkspaceCaller caller, CancellationToken cancellationToken)
    {
        var workspace = caller.Workspace;
        var views = await follows.ViewsAsync(workspace.Id, cancellationToken);
        var names = await people.NamesAsync([.. await notes.PeopleAsync(workspace.Id, cancellationToken), .. views.Select(v => v.CreatedBy)],
            cancellationToken);
        string? Name(Guid? id) => id is { } person ? Person.Of(person, names).Name : null;

        await using var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true);
        await using (var readme = new StreamWriter(zip.CreateEntry("README.txt").Open()))
            await readme.WriteAsync(Readme);
        await AddAsync(zip, "records", notes.RecordsAsync(workspace.Id), cancellationToken,
            ("ID", r => r.Id), ("Kind", r => r.Kind), ("Title", r => r.Title), ("Date", r => r.Date), ("Source", r => r.Url),
            ("Link", r => ToolText.DevelopmentLink(app, workspace.Slug, r.Id)), ("Assigned to", r => Name(r.AssigneeId)),
            ("Tags", r => string.Join("; ", r.Tags)), ("Changed", r => r.UpdatedAt));
        await AddAsync(zip, "notes", notes.NotesAsync(workspace.Id), cancellationToken,
            ("ID", n => n.Id), ("Record", n => n.DevelopmentId), ("Text", n => n.Text), ("Person", n => Name(n.AuthorId)),
            ("Written", n => n.CreatedAt), ("Changed", n => n.EditedAt));
        await AddAsync(zip, "views", views.ToAsyncEnumerable(), cancellationToken,
            ("ID", v => v.Id), ("Name", v => v.Name), ("Filters", v => v.Query), ("Person", v => Name(v.CreatedBy)),
            ("Created", v => v.CreatedAt), ("Changed", v => v.UpdatedAt));
        await AddAsync(zip, "follows", (await follows.FollowsAsync(workspace.Id, caller.User.Id, cancellationToken)).ToAsyncEnumerable(),
            cancellationToken,
            ("ID", f => f.Id), ("Kind", f => f.TargetKind), ("Followed", f => f.TargetId), ("Name", f => f.Label),
            ("Followed by", f => f.UserId is null ? "Team" : "You"), ("Added", f => f.CreatedAt));
    }

    private static async Task AddAsync<T>(ZipArchive zip, string name, IAsyncEnumerable<T> rows, CancellationToken cancellationToken,
        params (string Name, Func<T, object?> Value)[] columns)
    {
        await using var file = new StreamWriter(zip.CreateEntry(name + ".csv").Open());
        await file.WriteAsync(Csv.ByteOrderMark + Csv.Line(columns.Select(c => (object?)c.Name)));
        await foreach (var row in rows.WithCancellation(cancellationToken))
            await file.WriteAsync(Csv.Line(columns.Select(c => c.Value(row))));
    }
}

/// <summary>Bound the actual ZIP, including its directory, before writing to disk. The caller owns the file.</summary>
internal sealed class ArchiveOutput(Stream file, long limit = 128L * 1024 * 1024) : Stream
{
    private long _remaining = limit;

    private void Reserve(int bytes)
    {
        if (bytes > _remaining)
            throw new RuleException(413, "The workspace ZIP exceeds 128 MiB.");
        _remaining -= bytes;
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        Reserve(buffer.Length);
        file.Write(buffer);
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
    {
        Reserve(buffer.Length);
        return file.WriteAsync(buffer, ct);
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
        WriteAsync(buffer.AsMemory(offset, count), ct).AsTask();

    public override void Flush() => file.Flush();
    public override Task FlushAsync(CancellationToken ct) => file.FlushAsync(ct);
    public override bool CanWrite => true;
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
