using Akbura.Workspaces;
using Akbura.Workspaces.Completion;
using Akbura.Workspaces.Documents;
using Akbura.Workspaces.Projects;
using Akbura.Workspaces.Projection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using System.Collections.Immutable;
using System.Globalization;

namespace Akbura.Playground.Browser.Workspace;

/// <summary>
/// Owns the worker's managed state. Calls are serialized by WorkspaceBridge; no UI scheduler,
/// filesystem discovery, MSBuild host, or Avalonia editor is needed by the language services.
/// </summary>
internal sealed class PlaygroundWorkspaceSession : IDisposable
{
    private const string RootNamespace = "Akbura.Playground";
    private const int MaximumCompletionSnapshots = 8;
    private readonly AkburaWorkspace _workspace;
    private readonly Dictionary<string, ExampleState> _examples = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DocumentState> _documents = new(StringComparer.Ordinal);
    private readonly OrderedDictionary<string, CompletionSnapshot> _completions =
        new(MaximumCompletionSnapshots, StringComparer.Ordinal);
    private long _completionSequence;

    public PlaygroundWorkspaceSession(ImmutableArray<MetadataReference> references, Func<string, string> readExample)
    {
        var definitions = new (string Id, string Name, string[] Paths)[]
        {
            ("counter", "Counter", ["Preview.akbura"]),
            ("purity-ui", "Purity UI", ["Examples/PurityUI/CreditCard.akbura"]),
            ("control-themes", "AKCSS control themes", [
                "Examples/ControlThemes/ThemePreview.akbura", "Examples/ControlThemes/ButtonThemes.akcss"]),
        };
        AkburaWorkspace? workspace = null;
        try
        {
            foreach (var definition in definitions)
            {
                var directory = Path.GetFullPath(Path.Combine("Playground", definition.Id));
                // Roslyn's concurrent compiler paths synchronously wait for worker tasks.
                // This .NET runtime has one thread; the JavaScript worker provides isolation.
                var compilation = CSharpCompilation.Create("Akbura.Playground.Editor." + definition.Id,
                    references: references,
                    options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false));
                var context = new ProjectContext(ProjectId.CreateNewId(), string.Empty, directory, RootNamespace,
                    compilation, ImmutableArray<ProjectReference>.Empty);
                AkburaProjectId projectId;
                if (workspace is null)
                {
                    workspace = new AkburaWorkspace(context);
                    projectId = workspace.DefaultProjectId;
                }
                else
                {
                    projectId = workspace.AddOrUpdateProject(context).Id;
                }

                var example = new ExampleState(definition.Id, definition.Name, projectId,
                    new PreviewCompiler(references, RootNamespace, directory, concurrentBuild: false));
                foreach (var path in definition.Paths)
                {
                    var filePath = Path.GetFullPath(path, directory);
                    var uri = new UriBuilder { Scheme = Uri.UriSchemeFile, Host = string.Empty, Path = filePath }.Uri;
                    var document = new DocumentState(example, path, filePath, uri, SourceText.From(readExample(path)));
                    example.Documents.Add(document);
                    _documents.Add(uri.AbsoluteUri, document);
                }
                _examples.Add(example.Id, example);
            }
            _workspace = workspace!;
        }
        catch
        {
            workspace?.Dispose();
            throw;
        }
    }

    public async Task<object> DispatchAsync(WorkspaceRequest request)
    {
        if (request.Method == "initialize")
        {
            return new
            {
                examples = _examples.Values.Select(example => new
                {
                    id = example.Id,
                    name = example.Name,
                    entryUri = example.Documents[0].Uri.AbsoluteUri,
                    projectVersion = example.Version,
                    files = example.Documents.Select(document => new
                    {
                        uri = document.Uri.AbsoluteUri,
                        path = document.Path,
                        language = document.Path.EndsWith(".akcss", StringComparison.OrdinalIgnoreCase) ? "akcss" : "akbura",
                        text = document.Text.ToString(),
                        version = document.Version,
                    }).ToArray(),
                }).ToArray(),
            };
        }
        if (request.Method == "compile")
        {
            return Compile(request);
        }

        var document = GetDocument(request.Uri);
        if (request.Method == "change")
        {
            return Change(document, request);
        }
        if (!IsCurrent(document, request))
        {
            return Stale(document);
        }

        return request.Method switch
        {
            "complete" => await CompleteAsync(document, request),
            "resolveCompletion" => await ResolveCompletionAsync(document, request),
            "hover" => await HoverAsync(document, request.Position),
            "diagnostics" => Analyze(document, includeDiagnostics: true, includeClassifications: false),
            "classify" => Analyze(document, includeDiagnostics: false, includeClassifications: true),
            "analyze" => Analyze(document, includeDiagnostics: true, includeClassifications: true),
            _ => throw new ArgumentException($"Unknown workspace method '{request.Method}'.", nameof(request)),
        };
    }

    private object Change(DocumentState document, WorkspaceRequest request)
    {
        if (request.Version is not { } version || version <= 0)
        {
            throw new ArgumentException("A positive Monaco model version is required.", nameof(request));
        }
        SourceText updated;
        if (request.Text is { } completeText)
        {
            if (version < document.Version)
            {
                return Stale(document, resync: true);
            }
            updated = SourceText.From(completeText);
            if (version == document.Version && !document.Text.ContentEquals(updated))
            {
                throw new InvalidOperationException("A full resynchronization cannot replace different text at the same document version.");
            }
        }
        else
        {
            if (request.BaseVersion != document.Version || version <= document.Version)
            {
                return Stale(document, resync: true);
            }
            updated = DocumentTextChanges.Apply(document.Text, request.Changes
                ?? throw new ArgumentException("A change batch or full text is required.", nameof(request)));
        }

        if (version != document.Version || !document.Text.ContentEquals(updated))
        {
            document.Text = updated;
            document.Version = version;
            document.Example.Version = checked(document.Example.Version + 1);
            document.Example.CachedPreview = null;
            for (var index = _completions.Count - 1; index >= 0; index--)
            {
                if (_completions.GetAt(index).Value.Document.Example == document.Example)
                {
                    _completions.RemoveAt(index);
                }
            }
        }

        return new { uri = document.Uri.AbsoluteUri, version = document.Version, projectVersion = document.Example.Version };
    }

    private async Task<object> CompleteAsync(DocumentState document, WorkspaceRequest request)
    {
        ValidatePosition(document, request.Position);
        var context = GetContext(document);
        var syntax = document.GetSyntax();
        var native = _workspace.LanguageServices.Completion.GetCompletions(syntax, context, request.Position);
        var candidates = new List<CompletionCandidate>();

        foreach (var item in native.Items)
        {
            var suggestion = new CompletionSuggestion(candidates.Count, item.DisplayText, Kind(item.Kind), item.Suffix,
                item.FilterText, item.SortText,
                new SourceRange(native.ApplicableSpan.Start, native.ApplicableSpan.Length), item.InsertText,
                [], item.CaretOffsetFromEnd, item.TriggerCompletionAfterInsert);
            // Without an import the public result already contains the exact replacement and caret.
            // Import edits can affect the primary insertion too, so resolve those before presenting it.
            if (item.NamespaceImport is not null)
            {
                var change = native.GetCompletionChange(syntax, request.Position, suggestion.Id);
                suggestion = CompletionChanges.Adapt(suggestion, change, document.Text.Length, request.Position);
            }
            candidates.Add(new CompletionCandidate(suggestion, item, null));
        }

        var incomplete = native.IsIncomplete;
        if (syntax.TryGetCSharpCompletionContext(request.Position, out _))
        {
            var character = request.TriggerCharacter is { Length: > 0 } triggerCharacter ? triggerCharacter[0] : '\0';
            var trigger = new AkburaProjectedCompletionTrigger(request.IsExplicit, request.IsIncomplete, character)
            {
                IncludeCanonicalChanges = true,
            };
            var projected = await _workspace.LanguageServices.ProjectedCSharp.GetCompletionsAsync(
                syntax, context, request.Position, trigger);
            if (projected is { } result)
            {
                incomplete |= result.IsIncomplete;
                foreach (var item in result.Items)
                {
                    if (item.Change is not { } change)
                    {
                        continue;
                    }
                    var suggestion = new CompletionSuggestion(candidates.Count, item.DisplayText, item.Kind.ToString(),
                        item.Detail, item.FilterText, item.SortText, new SourceRange(item.SourceSpan.Start, item.SourceSpan.Length),
                        item.InsertText, [], 0, false);
                    suggestion = CompletionChanges.Adapt(suggestion, change, document.Text.Length, request.Position);
                    candidates.Add(new CompletionCandidate(suggestion, null, item));
                }
            }
        }

        if (_completions.Count == MaximumCompletionSnapshots)
        {
            _completions.RemoveAt(0);
        }
        var completionId = (++_completionSequence).ToString(CultureInfo.InvariantCulture);
        _completions.Add(completionId, new CompletionSnapshot(document, document.Version, document.Example.Version,
            request.Position, syntax, context, candidates));

        var items = new CompletionSuggestion[candidates.Count];
        for (var index = 0; index < candidates.Count; index++)
        {
            items[index] = candidates[index].Suggestion;
        }

        return new
        {
            uri = document.Uri.AbsoluteUri,
            version = document.Version,
            projectVersion = document.Example.Version,
            completionId,
            incomplete,
            items,
        };
    }

    private async Task<object> ResolveCompletionAsync(DocumentState document, WorkspaceRequest request)
    {
        if (request.CompletionId is not { } id || !_completions.TryGetValue(id, out var snapshot) ||
            snapshot.Document != document || snapshot.Version != document.Version ||
            snapshot.ProjectVersion != document.Example.Version || (uint)request.ItemId >= (uint)snapshot.Items.Count)
        {
            return Stale(document);
        }

        var candidate = snapshot.Items[request.ItemId];
        var suggestion = candidate.Suggestion;
        if (candidate.Native is { } native)
        {
            suggestion = suggestion with { Documentation = native.Description };
        }
        else if (candidate.Projected is { } projected)
        {
            var resolution = await _workspace.LanguageServices.ProjectedCSharp.ResolveCompletionAsync(
                snapshot.Syntax, snapshot.Context, snapshot.Position, projected.ResolveKey);
            if (resolution is { } resolved)
            {
                suggestion = suggestion with { Detail = resolved.Detail, Documentation = resolved.Documentation };
            }
        }

        return new
        {
            uri = document.Uri.AbsoluteUri,
            version = document.Version,
            projectVersion = document.Example.Version,
            item = suggestion,
        };
    }

    private async Task<object> HoverAsync(DocumentState document, int position)
    {
        ValidatePosition(document, position);
        var context = GetContext(document);
        var info = _workspace.LanguageServices.QuickInfo.GetQuickInfo(context, position)
            ?? await _workspace.LanguageServices.ProjectedCSharp.GetQuickInfoAsync(document.GetSyntax(), context, position);
        return new
        {
            uri = document.Uri.AbsoluteUri,
            version = document.Version,
            projectVersion = document.Example.Version,
            hover = info is null ? null : new
            {
                start = info.SourceSpan.Start,
                length = info.SourceSpan.Length,
                text = string.Join("\n\n", new[] { info.Signature }.Concat(info.Details).Where(part => !string.IsNullOrWhiteSpace(part))),
            },
        };
    }

    private object Analyze(DocumentState document, bool includeDiagnostics, bool includeClassifications)
    {
        var context = GetContext(document);
        var span = new TextSpan(0, document.Text.Length);
        var markers = includeDiagnostics
            ? _workspace.LanguageServices.Diagnostics.GetDiagnostics(context, span).Select(diagnostic => new
            {
                start = diagnostic.Span.Start,
                length = diagnostic.Span.Length,
                code = diagnostic.Code,
                message = diagnostic.Message,
                severity = diagnostic.Severity.ToString(),
            }).ToArray()
            : null;
        var tokens = includeClassifications
            ? _workspace.LanguageServices.Classification.GetClassifications(context, span).Select(classification => new
            {
                start = classification.Span.Start,
                length = classification.Span.Length,
                kind = classification.Kind.ToString(),
            }).ToArray()
            : null;
        return new
        {
            uri = document.Uri.AbsoluteUri,
            version = document.Version,
            projectVersion = document.Example.Version,
            markers,
            tokens,
        };
    }

    private object Compile(WorkspaceRequest request)
    {
        if (request.ExampleId is not { } id || !_examples.TryGetValue(id, out var example))
        {
            throw new ArgumentException("A known example ID is required.", nameof(request));
        }
        if (request.ProjectVersion != example.Version)
        {
            return new { exampleId = example.Id, projectVersion = example.Version, stale = true };
        }

        if (example.CachedPreview is { } cached && cached.ProjectVersion == example.Version)
        {
            return cached;
        }

        var sources = ImmutableArray.CreateBuilder<(string FilePath, SourceText Text)>(example.Documents.Count);
        foreach (var document in example.Documents)
        {
            sources.Add((document.FilePath, document.Text));
        }
        var result = example.Compiler.Compile(sources.MoveToImmutable(), example.Documents[0].FilePath, CancellationToken.None);
        var response = new PreviewResponse(example.Id, example.Version, result.Success, result.Diagnostics,
            result.Image is { } image ? Convert.ToBase64String(image) : null, result.ComponentTypeName);
        if (result.Success)
        {
            example.CachedPreview = response;
        }
        return response;
    }

    private AkburaDocumentContext GetContext(DocumentState document)
    {
        var example = document.Example;
        if (example.SynchronizedVersion != example.Version)
        {
            // Synchronize all files together: a changed AKCSS module invalidates component semantics.
            var inputs = example.Documents.Select(file => new AkburaDocumentInput(file.Uri, file.Text)).ToImmutableArray();
            _workspace.SynchronizeProjectDocuments(example.ProjectId, inputs);
            example.SynchronizedVersion = example.Version;
        }
        return _workspace.CurrentSolution.TryGetDocumentContext(document.Uri, out var context)
            ? context
            : throw new InvalidOperationException("The workspace did not synchronize the requested document.");
    }

    private DocumentState GetDocument(string? uri) => uri is not null && _documents.TryGetValue(uri, out var document)
        ? document
        : throw new ArgumentException("A known document URI is required.", nameof(uri));

    private static bool IsCurrent(DocumentState document, WorkspaceRequest request) =>
        request.Version == document.Version && (request.ProjectVersion is null || request.ProjectVersion == document.Example.Version);

    private static object Stale(DocumentState document, bool resync = false) => new
    {
        uri = document.Uri.AbsoluteUri,
        version = document.Version,
        projectVersion = document.Example.Version,
        stale = true,
        resync,
    };

    private static void ValidatePosition(DocumentState document, int position)
    {
        if ((uint)position > (uint)document.Text.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(position));
        }
    }

    private static string Kind(AkburaCompletionKind kind) => kind switch
    {
        AkburaCompletionKind.Component or AkburaCompletionKind.ClosingTag or AkburaCompletionKind.MarkupExtension => "Class",
        AkburaCompletionKind.Property or AkburaCompletionKind.PropertyElement => "Property",
        AkburaCompletionKind.Event => "Event",
        AkburaCompletionKind.Command or AkburaCompletionKind.Hook => "Function",
        AkburaCompletionKind.Parameter => "Variable",
        AkburaCompletionKind.Keyword => "Keyword",
        AkburaCompletionKind.AkcssColor => "Color",
        AkburaCompletionKind.AkcssModule => "Module",
        AkburaCompletionKind.AkcssValue => "Value",
        _ => "Text",
    };

    public void Dispose()
    {
        _completions.Clear();
        _workspace.Dispose();
    }

    /// <summary>
    /// Carries the emitted assembly and diagnostics for one exact project revision.
    /// </summary>
    private sealed record PreviewResponse(string ExampleId, int ProjectVersion, bool Success,
        ImmutableArray<string> Diagnostics, string? ImageBase64, string? ComponentTypeName);

    /// <summary>
    /// Tracks one example and retains only its current successful preview for repeated runs.
    /// </summary>
    private sealed class ExampleState(string id, string name, AkburaProjectId projectId, PreviewCompiler compiler)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public AkburaProjectId ProjectId { get; } = projectId;
        public PreviewCompiler Compiler { get; } = compiler;
        public PreviewResponse? CachedPreview { get; set; }
        public List<DocumentState> Documents { get; } = [];
        public int Version { get; set; } = 1;
        public int SynchronizedVersion { get; set; }
    }

    private sealed class DocumentState(ExampleState example, string path, string filePath, Uri uri, SourceText text)
    {
        private AkburaSyntacticDocument? _syntax;
        public ExampleState Example { get; } = example;
        public string Path { get; } = path;
        public string FilePath { get; } = filePath;
        public Uri Uri { get; } = uri;
        public SourceText Text { get; set; } = text;
        public int Version { get; set; } = 1;

        public AkburaSyntacticDocument GetSyntax()
        {
            _syntax = _syntax is null
                ? AkburaSyntacticDocument.Parse(Text, FilePath)
                : _syntax.WithText(Text, Text.GetChangeRanges(_syntax.Text));
            return _syntax;
        }
    }

    private sealed record CompletionCandidate(
        CompletionSuggestion Suggestion, AkburaCompletionItem? Native, AkburaProjectedCompletionItem? Projected);

    private sealed record CompletionSnapshot(
        DocumentState Document, int Version, int ProjectVersion, int Position,
        AkburaSyntacticDocument Syntax, AkburaDocumentContext Context, List<CompletionCandidate> Items);
}
