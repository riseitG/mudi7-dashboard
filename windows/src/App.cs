using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace MudiTray;

/// <summary>Opens the admin page. The login window only appears when signing in fails.</summary>
public sealed class App : Application
{
    static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MudiTray");

    [STAThread]
    static int Main()
    {
        // One instance per user; a second start just brings the first one's window to the front.
        const string name = @"Local\MudiTray";
        using var mutex = new Mutex(true, name, out var first);
        using var wake = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-open");
        if (!first) { AllowSetForegroundWindow(-1); wake.Set(); return 0; }

        var app = new App();
        app.Startup += (_, _) => app.Start(wake);
        return app.Run();
    }

    [DllImport("user32")] static extern bool AllowSetForegroundWindow(int process);

    readonly Settings settings = Settings.Load(DataDir);

    App()
    {
        ThemeMode = ThemeMode.System;
        ShutdownMode = ShutdownMode.OnLastWindowClose;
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

    void Start(EventWaitHandle wake)
    {
        ThreadPool.RegisterWaitForSingleObject(wake, (_, _) => Dispatcher.BeginInvoke(ToFront), null, -1, false);
        if (Credentials.Password.Length > 0) ShowWebsite(); else ShowLogin(null);
    }

    void ToFront()
    {
        if (MainWindow is not { } w) return;
        if (w.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(w);
        w.Activate();
    }

    void ShowWebsite()
    {
        var w = new WebsiteWindow(settings);
        w.SignInFailed += ShowLogin;
        Switch(w);
    }

    void ShowLogin(string? error)
    {
        var w = new LoginWindow(settings, error);
        w.Saved += ShowWebsite;
        Switch(w);
    }

    /// <summary>Opens the next window before closing the last one, which would otherwise end the app.</summary>
    void Switch(Window next)
    {
        var last = MainWindow;
        MainWindow = next;
        next.Show();
        if (last != next) last?.Close();
    }
}
