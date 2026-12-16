using System;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Projects the current session and project context into an immutable view for
/// both preview panels. Reading it never changes ownership or starts a process.
/// </summary>
internal readonly struct PreviewPresentation
{
    internal string Status { get; }
    internal string Prompt { get; }
    internal string Action { get; }
    internal string Summary { get; }
    internal string? Diagnostic { get; }
    internal bool Live { get; }
    internal bool ShowEnable { get; }
    internal bool ShowCodeOnly { get; }
    internal bool Warning { get; }
    internal bool Pending { get; }

    private PreviewPresentation(string status, string prompt, string action, string? error, string? warning,
        bool live = false, bool pending = false, bool enable = false, bool codeOnly = false)
    {
        Status = status;
        Prompt = prompt;
        Action = action;
        Live = live;
        Pending = pending;
        ShowEnable = enable;
        ShowCodeOnly = codeOnly;
        Diagnostic = error ?? warning;
        Warning = error == null && warning != null;
        Summary = Diagnostic == null ? "" :
            (live && error != null ? "Last successful preview. " : "") + FirstReason(Diagnostic);
    }

    internal static PreviewPresentation Create(PreviewSlot? slot, string? phase, bool live, string? error,
        string? warning, string message, bool emptyPin, int projectCount)
    {
        if (slot == null)
        {
            if (emptyPin)
                return new("Pin a file", "Pin an open component.", "", null, warning);
            if (projectCount > 0)
                return new("Choose project", "Select the project that owns this component.", "Choose project", null, warning);
            return new("Waiting for project", message, message == "Waiting for project…" ? "" : "Retry", null, warning);
        }

        if (slot.Running && !slot.Closing)
        {
            var status = error != null ? "Error" : phase ?? "Loading project";
            var prompt = live ? "" : error != null ? "Correct the component to resume the preview." : status + "…";
            return new(status, prompt, live ? "" : "Stop", error, warning, live);
        }
        if (error != null)
        {
            var prompt = error.StartsWith("Project build failed.", StringComparison.Ordinal)
                ? "Fix and save the Debug project, then retry."
                : "Preview stopped. Check the project and retry.";
            return new("Error", prompt, "Retry", error, warning, codeOnly: !slot.Pinned);
        }
        if (!slot.Stopped)
        {
            if (slot.Wait == "owner" && !slot.Explicit)
                return new("In use", "Preview is open in another view. Moving it here starts a new session and runs project code.",
                    "Show preview here", null, warning, codeOnly: !slot.Pinned);
            if (slot.Wait == "build")
                return new("Queued", "Waiting for another build of this project to finish.", "Cancel", null, warning, pending: true);
            if (slot.Wait == "limit")
                return new("Busy", "Preview slots in use. Choose More → Stop in one of the two running previews to free a slot.",
                    "Cancel", null, warning, pending: true);
            if (slot.Explicit || !slot.Pinned && slot.Permission == "enabled")
                return new("Starting", "Starting preview…", "Cancel", null, warning, pending: true);
        }

        var unknown = slot.Permission == "unknown";
        return new("Stopped", unknown ? "Preview builds and runs project code." : "Preview stopped.",
            unknown ? "Run once" : "Start", null, warning, enable: unknown, codeOnly: !slot.Pinned);
    }

    // Build output may begin with restore warnings. Prefer the first reported error
    // and keep its original file and position, even for generated sources.
    private static string FirstReason(string message)
    {
        const string buildPrefix = "Project build failed.";
        var start = message.StartsWith(buildPrefix, StringComparison.Ordinal) ? buildPrefix.Length : 0;
        while (start < message.Length && char.IsWhiteSpace(message[start])) start++;
        if (start == message.Length) return message.Trim();
        var error = message.IndexOf(": error ", start, StringComparison.OrdinalIgnoreCase);
        if (error >= 0 && !message.StartsWith("error ", StringComparison.OrdinalIgnoreCase))
        {
            start = Math.Max(start, message.LastIndexOf('\n', error) + 1);
            var slash = Math.Max(message.LastIndexOf('\\', error), message.LastIndexOf('/', error));
            if (slash >= start) start = slash + 1;
        }
        var end = message.IndexOf('\n', start);
        if (end < 0) end = message.Length;
        // Keep verbose Akbura identifiers in Details and Copy. Spend the limited
        // space in the banner on the reported position and the actual message.
        if (error >= start && error < end && message.IndexOf(": error AKBURA_", error, end - error,
            StringComparison.OrdinalIgnoreCase) == error)
        {
            var reason = message.IndexOf(':', error + 1, end - error - 1);
            if (reason >= 0 && reason + 1 < end)
                return message.Substring(start, error - start) + message.Substring(reason, end - reason).TrimEnd();
        }
        return message.Substring(start, end - start).Trim();
    }
}
