using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;

namespace Akbura.Preview.Host;

/// <summary>
/// Builds the project once for its resources and dependencies. Subsequent edits
/// are compiled in memory, leaving the project's files and build output alone.
/// </summary>
internal sealed class PreviewProject : IDisposable
{
    private readonly AssemblyDependencyResolver _resolver;
    private readonly string _directory;

    public PreviewProject(string outputPath)
    {
        _directory = Path.GetDirectoryName(outputPath)!;
        _resolver = new AssemblyDependencyResolver(outputPath);
        AssemblyLoadContext.Default.Resolving += ResolveManaged;
        AssemblyLoadContext.Default.ResolvingUnmanagedDll += ResolveNative;
    }

    public static async Task BuildAsync(string project, CancellationToken token)
    {
        var start = new ProcessStartInfo
        {
            FileName = Environment.ProcessPath!,
            WorkingDirectory = Path.GetDirectoryName(project)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            ArgumentList =
            {
                "build", project, "--configuration", "Debug", "--nologo", "--verbosity", "quiet",
                "-p:CopyLocalLockFileAssemblies=true", "-p:UseSharedCompilation=false", "-nodeReuse:false"
            }
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not build the project.");
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(token);
        var errors = process.StandardError.ReadToEndAsync(token);
        try
        {
            await process.WaitForExitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().ConfigureAwait(false);
            throw;
        }
        var log = await output.ConfigureAwait(false);
        var error = await errors.ConfigureAwait(false);
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Project build failed. {error}\n{log}".Trim());
    }

    // Read from streams so building again in the IDE can replace these DLLs.
    public static Assembly Load(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return AssemblyLoadContext.Default.LoadFromStream(stream);
    }

    private Assembly? ResolveManaged(AssemblyLoadContext context, AssemblyName name)
    {
        var path = _resolver.ResolveAssemblyToPath(name);
        if (path == null && name.Name != null)
            path = Path.Combine(_directory, name.Name + ".dll");
        return File.Exists(path) ? Load(path) : null;
    }

    private nint ResolveNative(Assembly assembly, string name)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(name);
        return path == null ? 0 : System.Runtime.InteropServices.NativeLibrary.Load(path);
    }

    public void Dispose()
    {
        AssemblyLoadContext.Default.Resolving -= ResolveManaged;
        AssemblyLoadContext.Default.ResolvingUnmanagedDll -= ResolveNative;
    }
}
