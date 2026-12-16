using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using System.ComponentModel.Composition;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Places the right preview outside the built-in scrolling controls.
/// </summary>
[Export(typeof(IWpfTextViewMarginProvider))]
[Name(PreviewMargin.RightName)]
[ContentType("Akbura")]
[TextViewRole(PredefinedTextViewRoles.PrimaryDocument)]
[MarginContainer(PredefinedMarginNames.Right)]
[Order(After = PredefinedMarginNames.RightControl)]
internal sealed class RightPreviewProvider : IWpfTextViewMarginProvider
{
    public IWpfTextViewMargin? CreateMargin(IWpfTextViewHost host, IWpfTextViewMargin container)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        return PreviewMargins.Attach(host, right: true);
    }
}
