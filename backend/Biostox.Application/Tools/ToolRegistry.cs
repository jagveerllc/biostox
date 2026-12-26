namespace Biostox.Application.Tools;

/// <summary>
/// The registered tools, in the order they were registered. A tool the assistant may call must only
/// read: the registry refuses to start otherwise.
/// </summary>
public sealed class ToolRegistry : IToolRegistry
{
    private readonly IReadOnlyList<IBiostoxTool> _tools;

    public ToolRegistry(IEnumerable<IBiostoxTool> tools)
    {
        _tools = tools.ToList();
        var duplicate = _tools.GroupBy(t => t.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new InvalidOperationException($"Two tools are named {duplicate.Key}.");
        var unsafeForAssistant = _tools.FirstOrDefault(t => t.Clients.Contains(ToolClient.Assistant) && t.Scope != ToolScope.Read);
        if (unsafeForAssistant is not null)
            throw new InvalidOperationException($"The assistant only reads, but {unsafeForAssistant.Name} needs {unsafeForAssistant.Scope}.");
    }

    public IReadOnlyList<IBiostoxTool> For(ToolClient client) => _tools.Where(t => t.Clients.Contains(client)).ToList();

    public IBiostoxTool? Find(string name) => _tools.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));
}
