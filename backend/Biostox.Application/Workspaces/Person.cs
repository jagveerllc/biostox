namespace Biostox.Application.Workspaces;

/// <summary>Somebody in a workspace, as the others see them.</summary>
public sealed record Person(Guid Id, string Name)
{
    /// <param name="names">From <see cref="IWorkspaceStore.NamesAsync"/>. Whoever isn't in it is gone.</param>
    public static Person Of(Guid id, IReadOnlyDictionary<Guid, string> names) => new(id, names.GetValueOrDefault(id) ?? "Former member");
}
