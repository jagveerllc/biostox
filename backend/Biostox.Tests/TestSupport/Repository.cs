namespace Biostox.Tests.TestSupport;

/// <summary>The repository checkout the tests run from: the directory that holds <c>backend/Biostox.slnx</c>.</summary>
internal static class Repository
{
    public static string Root { get; } = Find();

    private static string Find()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "backend", "Biostox.slnx")))
                return directory.FullName;
        throw new InvalidOperationException("The tests aren't running inside the repository checkout.");
    }
}
