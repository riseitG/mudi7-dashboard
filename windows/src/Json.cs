using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MudiTray;

/// <summary>Tolerant lookups in the router's answers, which vary by firmware.</summary>
static class J
{
    public static JsonNode? Path(JsonNode? node, string key) => (node as JsonObject)?[key];

    public static string? Str(JsonNode? n) => n is not JsonValue v ? null : v.GetValueKind() switch
    {
        JsonValueKind.String => v.GetValue<string>() is { Length: > 0 } s ? s : null,
        JsonValueKind.Number => v.ToJsonString(),
        _ => null,
    };

    public static int? Int(JsonNode? n) => int.TryParse(Str(n), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;
}
