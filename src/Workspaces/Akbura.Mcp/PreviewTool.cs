using Akbura.Language.Syntax;
using Akbura.Preview.Snapshot;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Akbura.Mcp;

/// <summary>
/// Registers the executable preview capability only for explicitly trusted sessions.
/// A successful response includes a native MCP image and its source identity.
/// </summary>
[McpServerToolType]
internal sealed class PreviewTool(ProjectSession session, PreviewWorker worker)
{
    [McpServerTool(Name = "akbura_preview_component", UseStructuredContent = true, OutputSchemaType = typeof(PreviewResponse),
        ReadOnly = false, Destructive = true, OpenWorld = true, Idempotent = false)]
    [Description("Render a saved .akbura component as a PNG at the requested viewport. Executes trusted project code in a fresh process. Use after saving and analyzing edits.")]
    public async Task<CallToolResult> PreviewAsync(
        [Description("Project-relative or absolute path of a registered .akbura component.")]
        string documentPath,
        [Description("Viewport width in DIP."), Range(SnapshotRequest.MinSize, SnapshotRequest.MaxSize)] int width = 800,
        [Description("Viewport height in DIP."), Range(SnapshotRequest.MinSize, SnapshotRequest.MaxSize)] int height = 600,
        [Description("Component theme: project, light or dark.")] string theme = "project",
        CancellationToken cancellationToken = default)
    {
        SnapshotResponse? identity = null;
        if (width is < SnapshotRequest.MinSize or > SnapshotRequest.MaxSize ||
            height is < SnapshotRequest.MinSize or > SnapshotRequest.MaxSize)
            return Error("invalid_size", $"Width and height must each be {SnapshotRequest.MinSize} to {SnapshotRequest.MaxSize} DIP.");
        if (theme is not ("project" or "light" or "dark"))
            return Error("invalid_theme", "Choose project, light or dark.");
        if (string.IsNullOrWhiteSpace(documentPath))
            return Error("unknown_document", "Select a registered .akbura component.");

        var view = await session.CaptureAsync(cancellationToken).ConfigureAwait(false);
        if (view.Snapshot is not { } snapshot)
            return Error(view.Status, view.Message!);
        if (session.SelectDocument(snapshot, documentPath, allowAkcss: false, out var error) is not { } context)
            return Error("unknown_document", error!);

        var document = context.Document;
        documentPath = document.FilePath;
        if (Path.GetFileName(documentPath).Equals("GlobalUsings.akbura", StringComparison.OrdinalIgnoreCase))
            return Error("unknown_document", "GlobalUsings.akbura contains imports and cannot be rendered.");

        // Projects can suppress generator diagnostics. Reject invalid saved input
        // before executing the application, even if the generator can emit a fallback.
        var analysis = session.Workspace.LanguageServices.DocumentAnalysis.AnalyzeDocument(
            context, cancellationToken: cancellationToken);
        identity = McpDiagnosticMapper.MapSnapshot(analysis.Snapshot);
        foreach (var issue in analysis.Diagnostics)
        {
            if (issue.Severity == AkburaDiagnosticSeverity.Error)
                return Error("compilation_failed", $"{issue.Id}: {issue.Message}");
        }
        if (!analysis.IsComplete)
            return Error("missing_references", string.Join(" ", analysis.IncompleteReasons));

        var request = new SnapshotRequest(session.Options.ProjectPath, session.Settings.GlobalProperties,
            documentPath, document.Text.ToString(), width, height, theme);
        var (image, failure) = await worker.RenderAsync(request, cancellationToken).ConfigureAwait(false);

        // The worker reads project dependencies independently. Discard a stale
        // frame or diagnostic if another save occurred while it was running.
        var current = await session.CaptureAsync(cancellationToken).ConfigureAwait(false);
        if (current.Snapshot == null)
            return Error(current.Status, current.Message!);
        if (current.Snapshot.Version != snapshot.Version)
            return Error("snapshot_changed", "Project sources changed during rendering. Retry the preview.");
        if (failure != null)
            return Error(failure.Code, failure.Message);

        var response = new PreviewResponse("completed", documentPath, width, height, theme, identity, null);
        return new CallToolResult
        {
            IsError = false,
            StructuredContent = JsonSerializer.SerializeToElement(response, McpTools.JsonOptions),
            Content =
            [
                new TextContentBlock { Text = $"{Path.GetFileName(documentPath)} · {width} × {height} DIP · {theme}" },
                ImageContentBlock.FromBytes(image, "image/png")
            ]
        };

        CallToolResult Error(string code, string message) =>
            McpTools.FormatResponse(new PreviewResponse(code, documentPath, width, height, theme, identity, new(code, message)),
                isError: true, message);
    }
}
