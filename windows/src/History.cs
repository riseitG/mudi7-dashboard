using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;

namespace MudiTray;

public record Sample(DateTime T, double Down, double Up);

/// <param name="Rsrp">Signal of the main connection.</param>
/// <param name="Cells">All connections, as "B20:-90:11|n78:-95:14" (band, RSRP, SINR).</param>
public record LogPoint(DateTime T, int Slot, string Rat, string Band, double? Rsrp, double? Sinr, double Down, double Up, string Cells = "")
{
    /// <summary>RSRP and SINR of one connection; of the main one if band is null.</summary>
    public (double? Rsrp, double? Sinr) Signal(string? band)
    {
        if (band is null) return (Rsrp, Sinr);
        foreach (var cell in Cells.Split('|'))
            if (cell.Split(':') is [var name, var rsrp, var sinr] && name == band) return (SignalLog.Num(rsrp), SignalLog.Num(sinr));
        // Points from before all connections were logged hold only the main one, which comes first in Band.
        return Cells == "" && Band.Split('+')[0] == band ? (Rsrp, Sinr) : (null, null);
    }

    public static string Join(IEnumerable<Cell> cells) =>
        string.Join('|', cells.Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.Band}:{c.Rsrp:0}:{c.Sinr:0}")));
}

/// <summary>Seven days of signal readings, one every 30 s, in a CSV file.</summary>
public sealed class SignalLog
{
    readonly string? file;
    public List<LogPoint> Points { get; } = [];

    public SignalLog(string? file)
    {
        this.file = file;
        if (file is null || !File.Exists(file)) return;
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-7);
            foreach (var line in File.ReadLines(file)) if (Read(line) is { } p && p.T > cutoff) Points.Add(p);
            File.WriteAllLines(file, Points.Select(Line));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    internal static double? Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    static LogPoint? Read(string line)
    {
        var f = line.Split(',');
        if (f.Length < 8 || !long.TryParse(f[0], out var ts) || ts is < 0 or > 99_999_999_999) return null;
        return new(DateTime.UnixEpoch.AddSeconds(ts), (int)(Num(f[1]) ?? 0), f[2], f[3], Num(f[4]), Num(f[5]), Num(f[6]) ?? 0, Num(f[7]) ?? 0, f.Length > 8 ? f[8] : "");
    }

    static string Line(LogPoint p) => string.Create(CultureInfo.InvariantCulture,
        $"{(long)(p.T - DateTime.UnixEpoch).TotalSeconds},{p.Slot},{p.Rat.Replace(',', ' ')},{p.Band.Replace(',', '+')},{p.Rsrp:0},{p.Sinr:0},{p.Down:0},{p.Up:0},{p.Cells.Replace(',', ' ')}");

    public void Append(LogPoint p)
    {
        if (Points.Count > 0 && (p.T - Points[^1].T).TotalSeconds is >= 0 and < 25) return;
        Points.Add(p);
        var cutoff = p.T.AddDays(-7);
        Points.RemoveAll(x => x.T < cutoff);
        if (file is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.AppendAllLines(file, [Line(p)]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>Rates in bits per second, ping in milliseconds.</summary>
public record SpeedResult(DateTime Date, double Down, double Up, double Ping, string? Carrier);

/// <summary>Runs from this PC through the Mudi, against Cloudflare's public speed test.</summary>
public static class SpeedTest
{
    const int DownBytes = 25_000_000, UpBytes = 8_000_000;
    const string Base = "https://speed.cloudflare.com/";

    public static async Task<(double Down, double Up, double Ping)> Run(Action<string> progress)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };

        progress("Measuring latency…");
        var ping = double.MaxValue;
        for (var i = 0; i < 5; i++)
        {
            var t = Stopwatch.StartNew();
            (await http.GetAsync(Base + "__down?bytes=0")).EnsureSuccessStatusCode();
            ping = Math.Min(ping, t.Elapsed.TotalMilliseconds);
        }

        progress("Testing download…");
        var sw = Stopwatch.StartNew();
        var data = await http.GetByteArrayAsync($"{Base}__down?bytes={DownBytes}");
        var down = data.Length * 8 / sw.Elapsed.TotalSeconds;

        progress("Testing upload…");
        using var body = new ByteArrayContent(new byte[UpBytes]);
        body.Headers.ContentType = new("application/octet-stream");
        sw.Restart();
        (await http.PostAsync(Base + "__up", body)).EnsureSuccessStatusCode();
        return (down, UpBytes * 8 / sw.Elapsed.TotalSeconds, ping);
    }
}

public sealed class BatteryEstimator
{
    readonly List<(DateTime T, double Pct, bool Charging)> samples = [];

    public void Add(int? pct, bool? charging)
    {
        if (pct is not { } p || charging is not { } c) return;
        var now = DateTime.UtcNow;
        if (samples.Count > 0 && samples[^1].Charging != c) samples.Clear();
        samples.Add((now, p, c));
        samples.RemoveAll(s => (now - s.T).TotalHours > 1);
    }

    /// <summary>Minutes until empty or full, from the last hour's trend.</summary>
    public double? MinutesRemaining()
    {
        if (samples.Count < 2) return null;
        var (a, b) = (samples[0], samples[^1]);
        var minutes = (b.T - a.T).TotalMinutes;
        if (minutes < 10 || Math.Abs(b.Pct - a.Pct) < 2) return null;
        var rate = (b.Pct - a.Pct) / minutes;
        return b.Charging && rate > 0 ? (100 - b.Pct) / rate : !b.Charging && rate < 0 ? b.Pct / -rate : null;
    }
}
