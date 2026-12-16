using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using System.ComponentModel.Composition;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Places the bottom preview outside the built-in scrolling controls.
/// </summary>
[Export(typeof(IWpfTextViewMarginProvider))]
[Name(PreviewMargin.BottomName)]
[ContentType("Akbura")]
[TextViewRole(PredefinedTextViewRoles.PrimaryDocument)]
[MarginContainer(PredefinedMarginNames.Bottom)]
[Order(After = PredefinedMarginNames.BottomControl)]
internal sealed class BottomPreviewProvider : IWpfTextViewMarginProvider
{
    public IWpfTextViewMargin? CreateMargin(IWpfTextViewHost host, IWpfTextViewMargin container)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        return PreviewMargins.Attach(host, right: false);
    }
}
