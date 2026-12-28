using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace MudiTray;

public enum IconStyle { SignalAndBattery, Signal, BatteryPercent }

/// <summary>Parts of the window that can be switched on and off. Saved by number, so add new ones at the end.</summary>
public enum Section
{
    // Off by default. Cellular, Devices and Sms are whole tabs.
    Throughput, Battery, Wifi, Cellular, Devices, Sms,
    // On by default: cards on the overview, then cards on the cellular tab.
    CellularCard, NetworkCard, SystemCard,
    Connection, Finder, History, Usage, SpeedTest, Failover, BandLock,
}

/// <summary>User settings and small bits of state, kept in %APPDATA%\MudiTray\settings.json. Never holds the password.</summary>
public sealed class Settings
{
    public string Host { get; set; } = "192.168.8.1";
    public string Username { get; set; } = "root";
    public double Interval { get; set; } = 5;
    public IconStyle Icon { get; set; } = IconStyle.SignalAndBattery;
    public string? Band { get; set; }   // the connection whose signal is shown; null for the main one
    public HashSet<Section> Sections { get; set; } = [];         // switched on; these are off by default
    public HashSet<Section> HiddenSections { get; set; } = [];   // switched off; these are on by default
    public bool Notify { get; set; } = true;
    public bool NotifyNewDevices { get; set; } = true;
    public bool Hotkey { get; set; } = true;
    public int? WindowX { get; set; }   // where the user dragged the window, in pixels; null for above the taskbar
    public int? WindowY { get; set; }
    public int[]? WebsiteWindow { get; set; }   // left, top, right, bottom, and 1 if maximized
    public HashSet<string>? KnownMacs { get; set; }   // null until the first device list arrives
    public HashSet<string>? SeenSms { get; set; }     // null until the first inbox arrives
    public List<SpeedResult> SpeedResults { get; set; } = [];

    static bool OnByDefault(Section s) => s >= Section.CellularCard;

    public bool Shows(Section s) => OnByDefault(s) ? !HiddenSections.Contains(s) : Sections.Contains(s);

    public void Show(Section s, bool on)
    {
        var set = OnByDefault(s) ? HiddenSections : Sections;
        if (on != OnByDefault(s)) set.Add(s); else set.Remove(s);
    }

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    static string PathIn(string dir) => Path.Combine(dir, "settings.json");
    string? dir;

    public static Settings Load(string dir)
    {
        Settings? s = null;
        try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(PathIn(dir))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        s ??= new();
        s.dir = dir;
        return s;
    }

    public void Save()
    {
        if (dir is null) return;   // sample-data mode
        try
        {
            Directory.CreateDirectory(dir);
            var tmp = PathIn(dir) + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
            File.Move(tmp, PathIn(dir), overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>The router password, in Windows Credential Manager (generic credential).</summary>
public static class Credentials
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct CREDENTIAL
    {
        public int Flags, Type;
        public string TargetName;
        public string? Comment;
        public long LastWritten;
        public int BlobSize;
        public IntPtr Blob;
        public int Persist, AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredReadW(string target, int type, int flags, out IntPtr cred);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredWriteW(ref CREDENTIAL cred, int flags);
    [DllImport("advapi32")]
    static extern void CredFree(IntPtr cred);

    const int Generic = 1, PersistLocalMachine = 2;

    public static string? Get(string target)
    {
        if (!CredReadW(target, Generic, 0, out var p)) return null;
        try
        {
            var c = Marshal.PtrToStructure<CREDENTIAL>(p);
            return c.BlobSize == 0 ? "" : Marshal.PtrToStringUni(c.Blob, c.BlobSize / 2);
        }
        finally { CredFree(p); }
    }

    public static void Set(string target, string user, string password)
    {
        var bytes = Encoding.Unicode.GetBytes(password);
        var blob = Marshal.AllocHGlobal(Math.Max(1, bytes.Length));
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var c = new CREDENTIAL
            {
                Type = Generic, TargetName = target, UserName = user, Blob = blob, BlobSize = bytes.Length, Persist = PersistLocalMachine,
            };
            if (!CredWriteW(ref c, 0)) throw new Win32Exception();
        }
        finally { Marshal.FreeHGlobal(blob); }
    }
}

public static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool Enabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("MudiTray") is string;
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("MudiTray", $"\"{Environment.ProcessPath}\" --background");
            else k.DeleteValue("MudiTray", throwOnMissingValue: false);
        }
    }
}

/// <summary>Short beeps whose pitch rises with signal quality.</summary>
public sealed class SignalTone
{
    volatile int frequency = 600;
    CancellationTokenSource? cts;

    public void Set(double? rsrp)
    {
        if (rsrp is { } r) frequency = (int)(300 + Math.Clamp((r + 125) / 50, 0, 1) * 1100);   // -125 dBm … -75 dBm
    }

    public void Start()
    {
        if (cts != null) return;
        cts = new();
        var token = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    using var player = new System.Media.SoundPlayer(Beep(frequency));
                    player.PlaySync();
                    await Task.Delay(360, token);
                }
            }
            catch (Exception) { /* cancelled, or no audio device: the finder works without sound */ }
        });
    }

    public void Stop() { cts?.Cancel(); cts = null; }

    static MemoryStream Beep(int hz)
    {
        const int rate = 44100, n = rate * 9 / 100, fade = 200;
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(n * 2);
        for (var i = 0; i < n; i++)
        {
            var envelope = Math.Min(1, Math.Min(i, n - i) / (double)fade);   // avoids clicks
            w.Write((short)(Math.Sin(2 * Math.PI * hz * i / rate) * 0.18 * envelope * short.MaxValue));
        }
        ms.Position = 0;
        return ms;
    }
}
