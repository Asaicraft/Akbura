using Akbura.Preview.Client;

namespace Akbura.Preview.Host;

/// <summary>
/// Combines independent display changes until the UI can apply them, including
/// while the project is building. The caller exchanges snapshots under its lock.
/// </summary>
internal struct PendingDisplay
{
    internal PreviewMessage? Size { get; private set; }
    internal PreviewOptions? Options { get; private set; }
    internal bool Focus { get; private set; }

    internal bool Accept(PreviewMessage message)
    {
        switch (message.Kind)
        {
            case "open":
                Options = message.Options?.IsValid() == true ? message.Options : PreviewOptions.Default;
                break;
            case "configure" when message.Options?.IsValid() == true:
                Options = message.Options;
                break;
            case "resize" when message.Width > 0 && message.Height > 0:
                Size = message;
                break;
            case "focus":
                Focus = true;
                break;
            default:
                return false;
        }
        return true;
    }
}
