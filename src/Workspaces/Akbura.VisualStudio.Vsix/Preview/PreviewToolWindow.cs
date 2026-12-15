using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Hosts the preview pane and ends its session when Visual Studio closes the frame.
/// </summary>
[Guid("ED8CA3E5-39C6-40F0-B007-5192A701D0C0")]
public sealed class PreviewToolWindow : ToolWindowPane, IVsWindowFrameNotify, IVsWindowFrameNotify2
{
    private readonly PreviewControl _control;
    private uint _cookie;

    public PreviewToolWindow() : base(null)
    {
        Caption = "Akbura Preview";
        Content = _control = new PreviewControl(this);
    }

    public override void OnToolWindowCreated()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        base.OnToolWindowCreated();
        if (Frame is IVsWindowFrame2 frame)
        {
            ErrorHandler.ThrowOnFailure(frame.Advise(this, out _cookie));
        }
    }

    int IVsWindowFrameNotify.OnShow(int state)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if ((__FRAMESHOW)state is __FRAMESHOW.FRAMESHOW_WinClosed or __FRAMESHOW.FRAMESHOW_WinHidden)
        {
            _control.Stop();
        }

        return VSConstants.S_OK;
    }

    int IVsWindowFrameNotify2.OnClose(ref uint saveOptions)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _control.Stop();
        return VSConstants.S_OK;
    }

    int IVsWindowFrameNotify.OnMove() => VSConstants.S_OK;
    int IVsWindowFrameNotify.OnSize() => VSConstants.S_OK;
    int IVsWindowFrameNotify.OnDockableChange(int dockable) => VSConstants.S_OK;

    protected override void Dispose(bool disposing)
    {
        if (!disposing)
        {
            base.Dispose(false);
            return;
        }

        ThreadHelper.ThrowIfNotOnUIThread();
        _control.Dispose();
        if (_cookie != 0 && Frame is IVsWindowFrame2 frame)
        {
            frame.Unadvise(_cookie);
            _cookie = 0;
        }

        base.Dispose(true);
    }
}
