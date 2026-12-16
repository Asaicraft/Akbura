using Akbura.BlackSilence;
using Akbura.Language;
using Akbura.Language.CodeGeneration;
using Akbura.Pools;
using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.MSBuild;
using System.Collections.Immutable;

namespace Akbura.Preview.Compiler;

/// <summary>
/// Compiles successive editor snapshots of one component against a fixed MSBuild project.
/// Callers serialize updates for the lifetime of the preview session.
/// </summary>
public sealed class PreviewCompiler : IDisposable
{
    private readonly MSBuildWorkspace _workspace;
    private readonly CSharpCompilation _compilation;
    private readonly CSharpCompilation? _overlay;
    private readonly string _hintName;
    private readonly string _inlineHintName;
    private GeneratorDriver _driver;
    private GeneratorDriver? _overlayDriver;
    private AdditionalText _document;
    private PreviewCompilation? _lastResult;

    private PreviewCompiler(
        MSBuildWorkspace workspace,
        Project project,
        CSharpCompilation compilation,
        AdditionalText document,
        CancellationToken cancellationToken)
    {
        _workspace = workspace;
        _compilation = compilation;
        _document = document;
        OutputPath = project.OutputFilePath ??
            throw new InvalidOperationException($"No output path was evaluated for '{project.FilePath}'.");

        var directory = Path.GetDirectoryName(project.FilePath!)!;
        var sourcePath = Path.GetRelativePath(directory, document.Path);
        if (Path.IsPathRooted(sourcePath) || sourcePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            sourcePath = Path.GetFileName(document.Path);
        }
        sourcePath = AkcssGeneratedModuleNames.NormalizeSourcePath(sourcePath);
        _hintName = ComponentDocumentWriter.GetHintName(Path.GetFileNameWithoutExtension(document.Path), sourcePath);
        _inlineHintName = AkcssDocumentWriter.GetHintName(
            AkburaGenerationCatalogBuilder.GetInlineAkcssModuleIdentity(sourcePath, 0));

        // Materialize the inputs before the first edit. The full driver can run much
        // later, when a previously independent view first references a sibling.
        var options = project.AnalyzerOptions;
        using var inputs = ImmutableArrayBuilder<AdditionalText>.Rent(options.AdditionalFiles.Length);
        using var siblings = ImmutableArrayBuilder<AdditionalText>.Rent();
        foreach (var file in options.AdditionalFiles)
        {
            if (ReferenceEquals(file, document))
            {
                inputs.Add(file);
                continue;
            }

            var isComponent = file.Path.EndsWith(".akbura", StringComparison.OrdinalIgnoreCase);
            if (!isComponent && !file.Path.EndsWith(".akcss", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var text = file.GetText(cancellationToken) ?? throw new IOException($"Cannot read '{file.Path}'.");
            var snapshot = new PreviewSource(file.Path, text);
            inputs.Add(snapshot);
            if (isComponent && !Path.GetFileName(file.Path).Equals(GlobalUsings.ComponentFileName, StringComparison.OrdinalIgnoreCase))
            {
                siblings.Add(snapshot);
            }
        }

        _driver = CSharpGeneratorDriver.Create(
            generators: [new AkburaBlackSilenceGenerator().AsSourceGenerator()],
            additionalTexts: inputs.ToImmutable(),
            parseOptions: (CSharpParseOptions)project.ParseOptions!,
            optionsProvider: options.AnalyzerConfigOptionsProvider);
        if (File.Exists(OutputPath))
        {
            _overlay = CreateOverlay(compilation, OutputPath);
            // Most edits only require one component, its styles and the project's imports.
            // Keep all the additional texts in the other driver for cross-component binding.
            _overlayDriver = _driver.RemoveAdditionalTexts(siblings.ToImmutable());
        }
    }

    public string OutputPath { get; }

    /// <summary>
    /// Loads build references, C# sources, other generators and all Akbura inputs once.
    /// The host builds project references before opening the session.
    /// </summary>
    public static Task<PreviewCompiler> OpenAsync(
        string projectPath,
        string documentPath,
        string configuration,
        string? targetFramework,
        CancellationToken cancellationToken)
    {
        var properties = new Dictionary<string, string>
        {
            ["Configuration"] = configuration,
            ["AkburaBlackSilenceDiagnostics"] = "Publish",
            ["AkburaDiagnosticPublisher"] = "Generator",
        };
        if (!string.IsNullOrWhiteSpace(targetFramework))
        {
            properties["TargetFramework"] = targetFramework;
        }
        return OpenAsync(projectPath, documentPath, properties, cancellationToken);
    }

    /// <summary>
    /// Reuses the caller's design-time properties when it already owns diagnostics.
    /// Changing diagnostic publishers would rewrite the watched analyzer config.
    /// </summary>
    public static async Task<PreviewCompiler> OpenAsync(
        string projectPath,
        string documentPath,
        IDictionary<string, string> properties,
        CancellationToken cancellationToken)
    {
        projectPath = Path.GetFullPath(projectPath);
        documentPath = Path.GetFullPath(documentPath, Path.GetDirectoryName(projectPath)!);
        if (!Path.GetExtension(documentPath).Equals(".akbura", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(documentPath).Equals(GlobalUsings.ComponentFileName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"'{documentPath}' must be an Akbura component.", nameof(documentPath));
        }

        if (!MSBuildLocator.IsRegistered)
        {
            MSBuildLocator.RegisterDefaults();
        }

        var workspace = MSBuildWorkspace.Create(properties);
        try
        {
            workspace.LoadMetadataForReferencedProjects = true;
            var project = await workspace.OpenProjectAsync(projectPath, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            foreach (var diagnostic in workspace.Diagnostics)
            {
                if (diagnostic.Kind == WorkspaceDiagnosticKind.Failure)
                {
                    throw new InvalidOperationException(diagnostic.Message);
                }
            }

            // The preview drives one BlackSilence instance explicitly. Leave generators
            // for AXAML, MVVM partials and the rest of the C# project in Roslyn's workspace.
            foreach (var analyzer in project.AnalyzerReferences)
            {
                if (string.Equals(Path.GetFileName(analyzer.FullPath), "Akbura.BlackSilence.dll", StringComparison.OrdinalIgnoreCase))
                {
                    project = project.RemoveAnalyzerReference(analyzer);
                }
            }

            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            foreach (var file in project.AnalyzerOptions.AdditionalFiles)
            {
                if (!string.Equals(file.Path, documentPath, comparison))
                {
                    continue;
                }

                if (await project.GetCompilationAsync(cancellationToken).ConfigureAwait(false) is not CSharpCompilation compilation)
                {
                    throw new InvalidOperationException($"'{projectPath}' must be a C# project.");
                }
                return new PreviewCompiler(workspace, project, compilation, file, cancellationToken);
            }
            throw new InvalidOperationException($"'{documentPath}' is not an AdditionalFiles item in '{projectPath}'.");
        }
        catch
        {
            workspace.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Replaces only the selected additional text. Broken edits remain in the driver
    /// so the next snapshot can repair them without a project reload.
    /// </summary>
    public PreviewCompilation Compile(string source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var document = _document is PreviewSource previous
            ? previous.WithContent(source)
            : PreviewSource.Create(_document.Path, source);
        if (ReferenceEquals(document, _document))
        {
            return _lastResult!;
        }

        var driver = _driver.ReplaceAdditionalText(_document, document);
        var overlayDriver = _overlayDriver?.ReplaceAdditionalText(_document, document);
        PreviewCompilation? result = null;
        if (overlayDriver != null)
        {
            overlayDriver = overlayDriver.RunGeneratorsAndUpdateCompilation(
                _compilation, out var output, out var diagnostics, cancellationToken);
            result = Emit(overlayDriver, output, diagnostics, _overlay, cancellationToken);
        }
        if (result == null)
        {
            driver = driver.RunGeneratorsAndUpdateCompilation(
                _compilation, out var output, out var diagnostics, cancellationToken);
            result = Emit(driver, output, diagnostics, null, cancellationToken)!;
        }
        cancellationToken.ThrowIfCancellationRequested();
        _driver = driver;
        _overlayDriver = overlayDriver;
        _document = document;
        _lastResult = result;
        return result;
    }

    public void Dispose() => _workspace.Dispose();

    private static CSharpCompilation CreateOverlay(CSharpCompilation project, string outputPath)
    {
        // Snapshot the built project without locking its output while the IDE rebuilds.
        using var stream = File.Open(outputPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var options = project.Options
            .WithOutputKind(OutputKind.DynamicallyLinkedLibrary)
            .WithMainTypeName(null)
            .WithModuleName(null)
            .WithSpecificDiagnosticOptions(project.Options.SpecificDiagnosticOptions.SetItem("CS0436", ReportDiagnostic.Suppress));
        return project.RemoveAllSyntaxTrees()
            .WithAssemblyName(project.AssemblyName + ".AkburaPreview")
            .WithOptions(options)
            .AddReferences(MetadataReference.CreateFromStream(stream, filePath: outputPath));
    }

    private PreviewCompilation? Emit(
        GeneratorDriver driver,
        Compilation output,
        ImmutableArray<Diagnostic> diagnostics,
        CSharpCompilation? overlay,
        CancellationToken cancellationToken)
    {
        using var messages = ImmutableArrayBuilder<string>.Rent();
        if (AppendDiagnostics(diagnostics, messages))
        {
            if (overlay != null)
            {
                // A missing sibling is expected in the narrow input set. Report only
                // syntax errors here and bind all semantic errors with the full project.
                messages.Clear();
                foreach (var diagnostic in diagnostics)
                {
                    if (diagnostic.Severity == DiagnosticSeverity.Error &&
                        diagnostic.Properties.TryGetValue("akbura.kind", out var kind) && kind == "syntax")
                    {
                        messages.Add(diagnostic.ToString());
                    }
                }
                if (messages.Count == 0)
                {
                    return null;
                }
            }
            return new PreviewCompilation(null, null, messages.ToImmutable());
        }

        var generated = driver.GetRunResult().Results[0].GeneratedSources;
        var component = GetComponent(generated, output, cancellationToken);
        if (component == null)
        {
            if (overlay != null)
            {
                return null;
            }
            messages.Add($"No component was generated for '{_document.Path}'.");
            return new PreviewCompilation(null, null, messages.ToImmutable());
        }

        var typeName = component.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat
            .WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.None));
        using var image = new MemoryStream();
        // A self-contained view can reference the running project's public types.
        // Partial classes and inline style modules need their other declarations.
        // Internal dependencies surface as binding errors and take the full path too.
        if (overlay != null)
        {
            if (component.DeclaringSyntaxReferences is not [var declaration] || HasInlineModule(generated))
            {
                return null;
            }
            output = overlay.AddSyntaxTrees(declaration.SyntaxTree);
        }

        var emit = output.Emit(image, cancellationToken: cancellationToken);
        if (!emit.Success && overlay != null)
        {
            return null;
        }
        AppendDiagnostics(emit.Diagnostics, messages);
        return emit.Success
            ? new PreviewCompilation(image.ToArray(), typeName, messages.ToImmutable())
            : new PreviewCompilation(null, null, messages.ToImmutable());
    }

    private bool HasInlineModule(ImmutableArray<GeneratedSourceResult> generated)
    {
        foreach (var source in generated)
        {
            if (source.HintName == _inlineHintName)
            {
                return true;
            }
        }
        return false;
    }

    private INamedTypeSymbol? GetComponent(
        ImmutableArray<GeneratedSourceResult> generated,
        Compilation output,
        CancellationToken cancellationToken)
    {
        foreach (var source in generated)
        {
            if (source.HintName != _hintName)
            {
                continue;
            }

            // The generated declaration accounts for explicit namespaces, linked files
            // and escaped identifiers. A filename alone cannot identify the runtime type.
            var root = source.SyntaxTree.GetCompilationUnitRoot(cancellationToken);
            var members = root.Members is [BaseNamespaceDeclarationSyntax ns] ? ns.Members : root.Members;
            if (members is [ClassDeclarationSyntax declaration])
            {
                return output.GetSemanticModel(source.SyntaxTree).GetDeclaredSymbol(declaration, cancellationToken);
            }
        }
        return null;
    }

    private static bool AppendDiagnostics(ImmutableArray<Diagnostic> diagnostics, ImmutableArrayBuilder<string> messages)
    {
        var hasErrors = false;
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Severity is DiagnosticSeverity.Error or DiagnosticSeverity.Warning)
            {
                messages.Add(diagnostic.ToString());
                hasErrors |= diagnostic.Severity == DiagnosticSeverity.Error;
            }
        }
        return hasErrors;
    }
}
