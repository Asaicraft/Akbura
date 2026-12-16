namespace Akbura.Mcp;

/// <summary>
/// Holds the project, configuration, and target framework selected at server startup.
/// </summary>
internal sealed record ProjectOptions(string ProjectPath, string Configuration, string? TargetFramework, bool EnablePreview = false)
{
    public const string Usage = """
        Usage: dotnet akbura-mcp.dll --project <absolute-csproj-path> [--configuration <name>] [--target-framework <tfm>] [--enable-preview]
        Enable preview only for trusted projects. Rendering executes project code in a separate process.
        """;

    public static ProjectOptions Parse(string[] args)
    {
        string? project = null;
        string? configuration = null;
        string? framework = null;
        var preview = false;
        for (var index = 0; index < args.Length; index++)
        {
            var option = args[index];
            if (option == "--enable-preview")
            {
                if (preview) throw new ArgumentException($"Repeated option '{option}'.");
                preview = true;
                continue;
            }
            if (index + 1 == args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(args[index + 1]))
            {
                throw new ArgumentException($"A value is required for {option}.");
            }

            var value = args[++index];
            switch (option)
            {
                case "--project" when project == null:
                    project = value;
                    break;
                case "--configuration" when configuration == null:
                    configuration = value;
                    break;
                case "--target-framework" when framework == null:
                    framework = value;
                    break;
                default:
                    throw new ArgumentException($"Unknown or repeated option '{option}'.");
            }
        }

        if (project == null || !Path.IsPathFullyQualified(project) ||
            !Path.GetExtension(project).Equals(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("--project must specify an absolute .csproj path.");
        }

        project = Path.GetFullPath(project);
        if (!File.Exists(project))
        {
            throw new FileNotFoundException("The selected project does not exist.", project);
        }

        return new(project, configuration ?? "Debug", framework, preview);
    }
}
