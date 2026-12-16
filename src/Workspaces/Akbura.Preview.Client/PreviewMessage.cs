using System.Text.Json;
using System.Text.Json.Serialization;

namespace Akbura.Preview.Client;

/// <summary>
/// A single UTF-8 JSON line on the private stdin/stdout channel of one preview.
/// Only the initial open request can select a project and document.
/// </summary>
internal sealed class PreviewMessage
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
    };

    public string Kind { get; set; } = "";
    public long Revision { get; set; }
    public long DisplayRevision { get; set; }
    public double EffectiveZoom { get; set; }
    public string? Project { get; set; }
    public string? Document { get; set; }
    public string? Text { get; set; }
    public long WindowHandle { get; set; }
    public PreviewOptions? Options { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    public string Encode() => JsonSerializer.Serialize(this, JsonOptions);

    public static PreviewMessage Decode(string line) =>
        JsonSerializer.Deserialize<PreviewMessage>(line, JsonOptions)
        ?? throw new InvalidDataException("Expected a preview message.");
}
