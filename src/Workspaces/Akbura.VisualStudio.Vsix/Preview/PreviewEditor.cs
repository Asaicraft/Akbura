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

    internal PreviewEditor(IWpfTextView view, ITextDocument document, string projectPath)
    {
        View = view;
        Document = document;
        ProjectPath = projectPath;
    }

    internal static string? FindProject(IWpfTextView view, IVsEditorAdaptersFactoryService adapters)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (Package.GetGlobalService(typeof(SVsUIShell)) is not IVsUIShell shell ||
            ErrorHandler.Failed(shell.GetDocumentWindowEnum(out var frames)))
            return null;

        var item = new IVsWindowFrame[1];
        while (frames.Next(1, item, out var count) == VSConstants.S_OK && count == 1)
        {
            var frame = item[0];
            if (ErrorHandler.Failed(frame.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out var docView)) ||
                docView is not Microsoft.VisualStudio.TextManager.Interop.IVsCodeWindow window)
                continue;

            if ((ErrorHandler.Succeeded(window.GetPrimaryView(out var primary)) && primary != null && adapters.GetWpfTextView(primary) == view) ||
                (ErrorHandler.Succeeded(window.GetSecondaryView(out var secondary)) && secondary != null && adapters.GetWpfTextView(secondary) == view))
            {
                if (ErrorHandler.Succeeded(frame.GetProperty((int)__VSFPROPID.VSFPROPID_Hierarchy, out var owner)) &&
                    owner is IVsProject project && ErrorHandler.Succeeded(project.GetMkDocument(VSConstants.VSITEMID_ROOT, out var path)))
                    return path;
            }
        }
        return null;
    }

    public static IWpfTextView ActiveView(IServiceProvider services)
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
            !PreviewSettings.Eligible(document.FilePath))
        {
            throw new InvalidOperationException("Open an .akbura file in the editor and choose Start.");
        }

        return view;
    }
}
