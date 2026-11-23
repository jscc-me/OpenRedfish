namespace OpenRedfish.Core.Tests;

internal static class TestPaths
{
    public static string RepositoryRoot { get; } = FindRepositoryRoot();

    public static string SpecDirectory => Path.Combine(RepositoryRoot, "spec", "ir");

    public static string SchemaDirectory => Path.Combine(RepositoryRoot, "spec", "schemas");

    public static string FixturesDirectory => Path.Combine(RepositoryRoot, "tests", "fixtures");

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "OpenRedfish.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            $"OpenRedfish.sln was not found above '{AppContext.BaseDirectory}'. Tests must run inside the repository.");
    }
}
