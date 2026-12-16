using Akbura.Preview.Compiler;
using Akbura.Preview.Host;
using System.Text;
using System.Text.Json;

namespace Akbura.Preview.Snapshot;

/// <summary>
/// Renders one revision in its own process. Project code and its Avalonia
/// application lifetime never run inside the requesting editor or MCP server.
/// </summary>
internal static class Program
{
    [STAThread]
    public static int Main()
    {
        using var output = Console.OpenStandardOutput();
        Console.SetOut(Console.Error);
        Console.SetIn(TextReader.Null);
        try
        {
            using var input = Console.OpenStandardInput();
            var request = JsonSerializer.Deserialize<SnapshotRequest>(input) ??
                throw new InvalidDataException("Expected a preview request.");
            if (request.Width is < SnapshotRequest.MinSize or > SnapshotRequest.MaxSize ||
                request.Height is < SnapshotRequest.MinSize or > SnapshotRequest.MaxSize ||
                request.Theme is not ("project" or "light" or "dark"))
                throw new InvalidDataException("Invalid preview size or theme.");

            Directory.SetCurrentDirectory(Path.GetDirectoryName(request.Project)!);
            using var compiler = PreviewCompiler.OpenAsync(request.Project, request.Document,
                request.GlobalProperties, CancellationToken.None).GetAwaiter().GetResult();
            if (!File.Exists(compiler.OutputPath))
                return Fail(SnapshotRequest.MissingOutput, "Build the selected project first. Missing " + compiler.OutputPath);

            var result = compiler.Compile(request.Source, CancellationToken.None);
            if (!result.Success)
                return Fail(SnapshotRequest.CompileFailure, string.Join(Environment.NewLine, result.Diagnostics));

            using var dependencies = new PreviewProject(compiler.OutputPath);
            var project = PreviewProject.Load(compiler.OutputPath);
            using var revision = new PreviewAssembly(result.AssemblyImage!);
            var png = SnapshotRenderer.Render(project, () => revision.CreateComponent(result.ComponentTypeName!),
                request.Width, request.Height, request.Theme);
            if (png.Length > SnapshotRequest.MaxImageBytes)
                return Fail(SnapshotRequest.ImageTooLarge, "The PNG exceeds 8 MiB. Choose a smaller viewport.");
            output.Write(png);
            return 0;
        }
        catch (Exception exception)
        {
            return Fail(SnapshotRequest.RenderFailure, exception.GetBaseException().Message);
        }

        int Fail(int code, string message)
        {
            output.Write(Encoding.UTF8.GetBytes(message.Length <= 4096 ? message : message[..4096]));
            return code;
        }
    }
}
