using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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

        var render = Array.IndexOf(args, "--render");
        if (render >= 0 && render + 1 < args.Length)
        {
            var app = new App();
            app.Startup += (_, _) => app.Render(args[render + 1], args.Contains("--dark"));
            return app.Run();
        }

        var demo = args.Contains("--demo");
        // One instance per user; a second start just opens the first one's window.
        var name = @"Local\MudiTray" + (demo ? "-demo" : "");
        using var mutex = new Mutex(true, name, out var first);
        using var wake = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-open");
        if (!first) { wake.Set(); return 0; }

        var main = new App();
        main.Startup += (_, _) => main.Start(demo, args.Contains("--background"), wake);
        return main.Run();
    }

    RouterStore store = null!;
    MainWindow window = null!;
    TrayIcon tray = null!;
    WebsiteWindow? website;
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

    void Start(bool demo, bool background, EventWaitHandle wake)
    {
        Theme.LoadStyles();
        Theme.Apply();
        store = demo ? RouterStore.Demo() : new RouterStore(Settings.Load(DataDir), DataDir, "MudiTray");
        window = new MainWindow(store);
        tray = new TrayIcon(store, window.Open, OpenWebsite, Quit);
        tray.Clicked += window.Toggle;
        store.Changed += tray.Update;
        store.Notification += tray.Notify;
        window.QuitRequested += Quit;
        window.WebsiteRequested += OpenWebsite;
        window.IconStyleChanged += tray.Update;

        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        ThreadPool.RegisterWaitForSingleObject(wake, (_, _) => Dispatcher.BeginInvoke(window.Open), null, -1, false);
        window.RegisterHotkey();

        _ = store.Run(stop.Token);
        if (!background || !store.HasPassword) window.Open();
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

    void OnPreferenceChanged(object s, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            Dispatcher.BeginInvoke(() => { Theme.Apply(); window.ThemeChanged(); tray.Update(); });
    }

    void Quit()
    {
        stop.Cancel();
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        store.SetFinder(false);
        tray.Dispose();   // otherwise a dead icon stays until the mouse passes over it
        Shutdown();
    }

    /// <summary>Writes each tab, filled with sample data, to a PNG file. Used for the screenshots in the README.</summary>
    void Render(string path, bool dark)
    {
        Theme.LoadStyles();
        Theme.Apply(dark);
        var demo = RouterStore.Demo();
        var w = new MainWindow(demo) { SizeToContent = SizeToContent.Height, MaxHeight = 4000, Left = -10000, Top = 0, ShowActivated = false };
        w.Show();
        foreach (var tab in Enum.GetValues<Tab>()) { w.ShowTab(tab); Save(tab.ToString()); }
        demo.Settings.Sections.Clear();
        w.ShowTab(Tab.Overview);
        Save("compact");
        Shutdown();

        void Save(string name)
        {
            Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var root = (FrameworkElement)w.Content;
            var bmp = new RenderTargetBitmap((int)(root.ActualWidth * 2), (int)(root.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
            bmp.Render(root);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(bmp) } };
            using var f = File.Create(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $"{Path.GetFileNameWithoutExtension(path)}-{name.ToLowerInvariant()}.png"));
            png.Save(f);
        }
    }
}
