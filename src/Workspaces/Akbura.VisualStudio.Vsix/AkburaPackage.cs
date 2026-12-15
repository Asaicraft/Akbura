using System;
using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Akbura.VisualStudio.Vsix.Preview;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace Akbura.VisualStudio.Vsix;

/// <summary>
/// Registers the Akbura commands and the on-demand preview window.
/// </summary>
[PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
[ProvideBindingPath]
[ProvideMenuResource("Menus.ctmenu", 1)]
[ProvideToolWindow(typeof(PreviewToolWindow), Style = VsDockStyle.Tabbed,
    Window = ToolWindowGuids80.SolutionExplorer, Transient = true)]
[Guid(PackageGuidString)]
public sealed class AkburaPackage : AsyncPackage
{
    public const string PackageGuidString = "A018AD96-EA47-4508-B674-9CB2FB9A5175";

    private static readonly CommandID PreviewCommand = new(
        new Guid("C76340B5-7E35-41A1-A0DB-2F3E760E1149"), 0x0100);

    protected override async Task InitializeAsync(CancellationToken cancellationToken,
        IProgress<ServiceProgressData> progress)
    {
        await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        if (await GetServiceAsync(typeof(IMenuCommandService)) is IMenuCommandService commands)
        {
            commands.AddCommand(new MenuCommand(ShowPreview, PreviewCommand));
        }
    }

    private void ShowPreview(object sender, EventArgs e)
    {
        JoinableTaskFactory.RunAsync(async () =>
        {
            await ShowToolWindowAsync(typeof(PreviewToolWindow), 0, true, DisposalToken);
        }).FileAndForget("Akbura/Preview/ShowWindow");
    }
}
