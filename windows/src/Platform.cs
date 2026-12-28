using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace MudiTray;

/// <summary>Kept in %APPDATA%\MudiTray\settings.json. Never holds the password.</summary>
public sealed class Settings
{
    public string Host { get; set; } = "192.168.8.1";
    public string Username { get; set; } = "root";
    public int[]? WebsiteWindow { get; set; }   // left, top, right, bottom, and 1 if maximized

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
        if (dir is null) return;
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
    const string Target = "MudiTray";

    /// <summary>Empty if none is saved.</summary>
    public static string Password
    {
        get
        {
            if (!CredReadW(Target, Generic, 0, out var p)) return "";
            try
            {
                var c = Marshal.PtrToStructure<CREDENTIAL>(p);
                return c.BlobSize == 0 ? "" : Marshal.PtrToStringUni(c.Blob, c.BlobSize / 2);
            }
            finally { CredFree(p); }
        }
    }

    public static void Save(string user, string password)
    {
        var bytes = Encoding.Unicode.GetBytes(password);
        var blob = Marshal.AllocHGlobal(Math.Max(1, bytes.Length));
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var c = new CREDENTIAL
            {
                Type = Generic, TargetName = Target, UserName = user, Blob = blob, BlobSize = bytes.Length, Persist = PersistLocalMachine,
            };
            if (!CredWriteW(ref c, 0)) throw new Win32Exception();
        }
        finally { Marshal.FreeHGlobal(blob); }
    }
}
