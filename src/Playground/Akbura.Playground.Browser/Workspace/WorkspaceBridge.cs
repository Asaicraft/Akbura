using Microsoft.CodeAnalysis;
using System.Collections.Immutable;
using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;

namespace Akbura.Playground.Browser.Workspace;

/// <summary>
/// Entry point for the dedicated JavaScript worker. It never starts Avalonia or touches the DOM.
/// </summary>
public static partial class WorkspaceBridge
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly SemaphoreSlim RequestGate = new(1, 1);
    private static PlaygroundWorkspaceSession? _session;

    [JSExport]
    public static async Task<string> Dispatch(string requestJson)
    {
        var request = JsonSerializer.Deserialize<WorkspaceRequest>(requestJson, JsonOptions)
            ?? throw new ArgumentException("A workspace request is required.", nameof(requestJson));
        await RequestGate.WaitAsync();
        try
        {
            if (request.Method == "dispose")
            {
                _session?.Dispose();
                _session = null;
                return "{}";
            }

            if (_session is null)
            {
                if (request.Method != "initialize")
                {
                    throw new InvalidOperationException("Initialize the workspace before requesting language services.");
                }
                _session = new PlaygroundWorkspaceSession(ReadCompilerReferences(), ReadExample);
            }

            var response = await _session.DispatchAsync(request);
            return JsonSerializer.Serialize(response, JsonOptions);
        }
        catch (Exception exception)
        {
            // JS interop surfaces the exception message; include the managed stack so
            // runtime-only failures retain the operation and their original call site.
            throw new InvalidOperationException($"Workspace request '{request.Method}' failed:\n{exception}", exception);
        }
        finally
        {
            RequestGate.Release();
        }
    }

    private static ImmutableArray<MetadataReference> ReadCompilerReferences()
    {
        const string prefix = "PlaygroundReferences.";
        var assembly = typeof(WorkspaceBridge).Assembly;
        var references = ImmutableArray.CreateBuilder<MetadataReference>();
        foreach (var name in assembly.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            if (!name.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }
            using var stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Compiler metadata '{name}' is missing.");
            using var image = new MemoryStream();
            stream.CopyTo(image);
            references.Add(MetadataReference.CreateFromImage(image.ToArray(), filePath: name[prefix.Length..]));
        }
        if (references.Count == 0)
        {
            throw new InvalidOperationException("The browser build did not embed compiler metadata.");
        }
        return references.ToImmutable();
    }

    private static string ReadExample(string path)
    {
        var assembly = typeof(PreviewCompiler).Assembly;
        var expected = "PlaygroundExamples." + path.Replace('\\', '/');
        var name = assembly.GetManifestResourceNames().SingleOrDefault(resource =>
            string.Equals(resource.Replace('\\', '/'), expected, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Example source '{path}' is missing.");
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
