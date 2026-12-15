using System;
using System.IO;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Captures a single editor and its owning project from the active document frame.
/// </summary>
internal sealed class PreviewEditor
{
    public IWpfTextView View { get; }
    public ITextDocument Document { get; }
    public string ProjectPath { get; }

    private PreviewEditor(IWpfTextView view, ITextDocument document, string projectPath)
    {
        View = view;
        Document = document;
        ProjectPath = projectPath;
    }

    public static PreviewEditor FromActiveDocument(IServiceProvider services)
    {
        ThreadHelper.ThrowIfNotOnUIThread();

        // The preview button has keyboard focus. Ask for the current document frame
        // so the editor and the project context of a linked file stay together.
        if (services.GetService(typeof(SVsShellMonitorSelection)) is not IVsMonitorSelection selection ||
            ErrorHandler.Failed(selection.GetCurrentElementValue(
                (uint)VSConstants.VSSELELEMID.SEID_DocumentFrame, out var current)) ||
            current is not IVsWindowFrame frame ||
            VsShellUtilities.GetTextView(frame) is not { } textView ||
            services.GetService(typeof(SComponentModel)) is not IComponentModel components ||
            components.GetService<IVsEditorAdaptersFactoryService>().GetWpfTextView(textView) is not { IsClosed: false } view ||
            !components.GetService<ITextDocumentFactoryService>().TryGetTextDocument(
                view.TextDataModel.DocumentBuffer, out var document) ||
            !string.Equals(Path.GetExtension(document.FilePath), ".akbura", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Open an .akbura file in the editor and choose Start.");
        }

        if (ErrorHandler.Failed(frame.GetProperty((int)__VSFPROPID.VSFPROPID_Hierarchy, out var hierarchy)) ||
            hierarchy is not IVsProject project ||
            ErrorHandler.Failed(project.GetMkDocument(VSConstants.VSITEMID_ROOT, out var projectPath)) ||
            !string.Equals(Path.GetExtension(projectPath), ".csproj", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The active file must belong to a loaded C# project.");
        }

        return new PreviewEditor(view, document, projectPath);
    }
}
