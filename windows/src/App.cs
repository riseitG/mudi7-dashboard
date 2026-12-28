using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace MudiTray;

public sealed class App : Application
{
    static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MudiTray");

    [STAThread]
    static int Main(string[] args)
    {
        // The UI is in English, and the router speaks JSON: no localized number formats.
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

        // One instance per user; a second start just opens the admin page.
        var name = @"Local\MudiTray";
        using var mutex = new Mutex(true, name, out var first);
        using var wake = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-open");
        if (!first) { wake.Set(); return 0; }

        var main = new App();
        main.Startup += (_, _) => main.Start(args.Contains("--background"), wake);
        return main.Run();
    }

    RouterStore store = null!;
    TrayIcon tray = null!;
    WebsiteWindow? website;
    SettingsWindow? settings;
    HwndSource? hotkeys;
    readonly CancellationTokenSource stop = new();

    App()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, e) =>
        {
            LogError(e.Exception);
            e.Handled = true;
        };
    }

    public static void LogError(Exception e)
    {
        try { Directory.CreateDirectory(DataDir); File.WriteAllText(Path.Combine(DataDir, "last-error.txt"), $"{DateTime.Now:O}\n{e}"); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { LogError(e); }
    }

    void Start(bool background, EventWaitHandle wake)
    {
        Theme.LoadStyles();
        Theme.Apply();
        store = new RouterStore(Settings.Load(DataDir), "MudiTray");
        tray = new TrayIcon(store, OpenWebsite, OpenSettings, Quit);
        store.Changed += tray.Update;
        store.Notification += tray.Notify;

        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        ThreadPool.RegisterWaitForSingleObject(wake, (_, _) => Dispatcher.BeginInvoke(OpenWebsite), null, -1, false);
        RegisterHotkey();

        _ = store.Run(stop.Token);
        if (!store.HasPassword) OpenSettings();
        else if (!background) OpenWebsite();
    }

    void OpenWebsite()
    {
        if (website is { IsCurrent: false }) website.Close();
        if (website is null)
        {
            var w = website = new WebsiteWindow(store);
            w.Closed += (_, _) => { if (website == w) website = null; };
            w.Show();
        }
        if (website is null) return;
        if (website.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(website);
        website.Activate();
    }

    void OpenSettings()
    {
        if (settings is null)
        {
            settings = new SettingsWindow(store);
            settings.Closed += (_, _) => settings = null;
            settings.Connected += OpenWebsite;
            settings.IconChanged += tray.Update;
            settings.HotkeyChanged += RegisterHotkey;
            settings.Show();
        }
        if (settings.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(settings);
        settings.Activate();
    }

    /// <summary>Ctrl+Alt+Shift+M. Plain Ctrl+Alt+M would swallow AltGr+M, which types "µ" on German keyboards.</summary>
    void RegisterHotkey()
    {
        hotkeys?.Dispose();
        hotkeys = null;
        if (!store.Settings.Hotkey) return;
        hotkeys = new HwndSource(new HwndSourceParameters("MudiTray hotkey") { ParentWindow = -3 });   // message-only window
        hotkeys.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (msg == 0x0312) { OpenWebsite(); handled = true; }
            return IntPtr.Zero;
        });
        if (!RegisterHotKey(hotkeys.Handle, 1, 0x4007, 0x4D)) tray.Notify("Shortcut not available", "Ctrl+Alt+Shift+M is already used by another program.");
    }

    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);

    void OnPreferenceChanged(object s, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            Dispatcher.BeginInvoke(() => { Theme.Apply(); tray.Update(); });
    }

    void Quit()
    {
        stop.Cancel();
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        hotkeys?.Dispose();
        tray.Dispose();   // otherwise a dead icon stays until the mouse passes over it
        Shutdown();
    }
}
