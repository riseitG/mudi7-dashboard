using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MudiTray;

/// <summary>Router responses vary by model and firmware, so lookups are tolerant: dotted paths and deep key search.</summary>
public static class J
{
    public static JsonNode? Path(JsonNode? node, string path)
    {
        foreach (var part in path.Split('.'))
        {
            node = node switch
            {
                JsonArray a when int.TryParse(part, out var i) => i < a.Count ? a[i] : null,
                JsonObject o => o[part],
                _ => null,
            };
        }
        return node;
    }

    /// <summary>The objects inside an array node; empty for anything else.</summary>
    public static List<JsonObject> Objects(JsonNode? n) => (n as JsonArray)?.OfType<JsonObject>().ToList() ?? [];

    /// <summary>Breadth-first search for the first plain value under any of the keys (case-insensitive).</summary>
    public static JsonNode? Find(JsonNode? root, params string[] keys)
    {
        var queue = new Queue<JsonNode>();
        if (root != null) queue.Enqueue(root);
        while (queue.TryDequeue(out var cur))
        {
            if (cur is JsonObject o)
            {
                var sorted = o.OrderBy(p => p.Key, StringComparer.Ordinal).ToList();
                foreach (var (k, v) in sorted)
                    if (v is JsonValue && Str(v) != null && keys.Contains(k, StringComparer.OrdinalIgnoreCase)) return v;
                foreach (var (_, v) in sorted) if (v is JsonObject or JsonArray) queue.Enqueue(v);
            }
            else if (cur is JsonArray a)
            {
                foreach (var v in a) if (v is JsonObject or JsonArray) queue.Enqueue(v);
            }
        }
        return null;
    }

    public static string? Str(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        switch (v.GetValueKind())
        {
            case JsonValueKind.String: var s = v.GetValue<string>(); return s.Length == 0 ? null : s;
            case JsonValueKind.Number: return v.ToJsonString();
            case JsonValueKind.True: return "1";
            case JsonValueKind.False: return "0";
            default: return null;
        }
    }

    public static double? Dbl(JsonNode? n)
    {
        var s = Str(n)?.Replace("dBm", "").Replace("dB", "").Replace("%", "").Trim();
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;
    }

    public static int? Int(JsonNode? n) => Dbl(n) is { } d && Math.Abs(d) < int.MaxValue ? (int)d : null;

    public static bool? Bool(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        return v.GetValueKind() switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => Dbl(v) != 0,
            JsonValueKind.String => v.GetValue<string>().ToLowerInvariant() is "1" or "true" or "yes" or "on" or "connected" or "up",
            _ => null,
        };
    }
}

public static class Fmt
{
    /// <summary>Formats bytes per second as a bit rate.</summary>
    public static string Rate(double bytesPerSecond) => (bytesPerSecond * 8) switch
    {
        < 1e3 and var b => F(b, "0") + " bps",
        < 1e6 and var b => F(b / 1e3, "0") + " Kbps",
        < 1e9 and var b => F(b / 1e6, "0.0") + " Mbps",
        var b => F(b / 1e9, "0.00") + " Gbps",
    };

    static string F(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
}
