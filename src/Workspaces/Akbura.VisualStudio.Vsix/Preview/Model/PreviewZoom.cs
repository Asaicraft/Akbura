using Akbura.Preview.Client;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Resolves adjacent manual percentages from the actual scale of the canvas.
/// An unmeasured Fit has no preferred direction yet.
/// </summary>
internal static class PreviewZoom
{
    private const double Epsilon = .00001d;
    internal static readonly int[] Steps = [25, 50, 75, 100, 125, 150, 200, 300, 400];

    internal static int? Step(PreviewOptions options, double? measuredScale, bool increase)
    {
        var percent = options.ZoomMode == "fit" ? measuredScale * 100d : options.ZoomPercent;
        if (!(percent > 0d)) return null;
        if (increase)
        {
            foreach (var step in Steps)
                if (step > percent + Epsilon) return step;
        }
        else
        {
            for (var i = Steps.Length - 1; i >= 0; i--)
                if (Steps[i] < percent - Epsilon) return Steps[i];
        }
        return null;
    }
}
