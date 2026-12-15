namespace Akbura.Preview.Client;

/// <summary>
/// Reports host progress, errors or a rendered revision on a background thread.
/// </summary>
public sealed class PreviewStatusEventArgs : EventArgs
{
    internal PreviewStatusEventArgs(PreviewMessage message)
    {
        Kind = message.Kind;
        Message = message.Text ?? "";
        Revision = message.Revision;
        WindowHandle = message.WindowHandle;
    }

    public string Kind { get; }
    public string Message { get; }
    public long Revision { get; }
    public long WindowHandle { get; }
}
