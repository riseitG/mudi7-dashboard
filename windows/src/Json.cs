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

    public static List<int> Ints(JsonNode? n) => (n as JsonArray)?.Select(Int).OfType<int>().ToList() ?? [];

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

    static readonly HashSet<string> Secret = new(StringComparer.OrdinalIgnoreCase)
    {
        "passwd", "password", "key", "psk", "sid", "token", "private_key", "preshared_key", "pin", "puk",
        "phone_number", "imsi", "imei", "iccid", "body",
    };

    public static JsonNode? Redact(JsonNode? n) => n switch
    {
        JsonObject o => new JsonObject(o.Select(p =>
            KeyValuePair.Create(p.Key, Secret.Contains(p.Key) ? JsonValue.Create("<redacted>") : Redact(p.Value)))),
        JsonArray a => new JsonArray(a.Select(Redact).ToArray()),
        _ => n?.DeepClone(),
    };
}

public static class Fmt
{
    static string F(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);

    public static string Num(double? v) => v is { } d ? F(d, "0") : "—";

    public static string Bytes(double b)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        var i = 0;
        while (b >= 1024 && i < units.Length - 1) { b /= 1024; i++; }
        return F(b, i < 2 ? "0" : i == 2 ? "0.#" : "0.##") + " " + units[i];
    }

    /// <summary>Formats bits per second.</summary>
    public static string Bps(double bits) => bits switch
    {
        < 1e3 => F(bits, "0") + " bps",
        < 1e6 => F(bits / 1e3, "0") + " Kbps",
        < 1e9 => F(bits / 1e6, "0.0") + " Mbps",
        _ => F(bits / 1e9, "0.00") + " Gbps",
    };

    /// <summary>Formats bytes per second as a bit rate.</summary>
    public static string Rate(double bytesPerSecond) => Bps(bytesPerSecond * 8);

    public static string Duration(double seconds)
    {
        var s = (long)seconds;
        long d = s / 86400, h = s % 86400 / 3600, m = s % 3600 / 60;
        return d > 0 ? $"{d}d {h}h" : h > 0 ? $"{h}h {m}m" : $"{m}m";
    }

    public static string? Mask(string? s, int keep = 4) =>
        s is null || s.Length <= keep ? s : new string('•', Math.Min(8, s.Length - keep)) + s[^keep..];
}
