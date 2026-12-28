using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace MudiTray;

/// <summary>The router's own admin page in a normal window, signed in with the saved password.</summary>
public sealed class WebsiteWindow : Window
{
    readonly Settings settings;
    readonly WebView2 web = new();
    readonly Uri home;
    bool rejected, closed;
    DateTime lastSignIn;

    /// <summary>The first sign-in failed, with the reason. Later failures are left to the page's own login form.</summary>
    public event Action<string>? SignInFailed;

    public WebsiteWindow(Settings settings)
    {
        this.settings = settings;
        home = new(GLClient.BaseUrl(settings.Host) + "/");
        Title = "Mudi admin page";
        Width = 1200;
        Height = 800;
        MinWidth = 400;
        MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = new TextBlock { Text = "Connecting to the Mudi…", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Loaded += async (_, _) => await Start();
        Closed += (_, _) => { closed = true; web.Dispose(); };
    }

    async Task Start()
    {
        string session;
        try { session = await NewSession(); }
        catch (Exception e)
        {
            if (e is not GLException) App.LogError(e);
            if (!closed) SignInFailed?.Invoke(e.Message);
            return;
        }
        if (closed) return;
        try
        {
            // Added only now, and visible: WebView2 gives the page no size if it starts while hidden.
            Content = web;
            // Without a folder of its own, WebView2 would write next to the exe.
            var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MudiTray", "WebView2");
            await web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, data));
            if (closed) return;
            web.CoreWebView2.NewWindowRequested += OnNewWindow;
            web.CoreWebView2.SourceChanged += async (_, _) => await OnSourceChanged();
            OpenPage(session);
        }
        catch (Exception e) when (!closed)
        {
            // Mostly a missing WebView2 runtime, which only Windows 11 always has.
            App.LogError(e);
            App.OpenUrl(home.AbsoluteUri);
            Close();
        }
        catch (Exception e) { App.LogError(e); }
    }

    Task<string> NewSession()
    {
        lastSignIn = DateTime.UtcNow;
        return new GLClient(settings.Host, settings.Username, Credentials.Password).Login();
    }

    /// <summary>The page keeps its session in a cookie. Without one it shows its own login form.</summary>
    void OpenPage(string session)
    {
        var cookies = web.CoreWebView2.CookieManager;
        cookies.AddOrUpdateCookie(cookies.CreateCookie("Admin-Token", session, home.Host, "/"));
        web.CoreWebView2.Navigate(home.AbsoluteUri);
    }

    /// <summary>Signs in again when the session has expired, for example while the PC was asleep.</summary>
    async Task OnSourceChanged()
    {
        if (closed || !Uri.TryCreate(web.CoreWebView2.Source, UriKind.Absolute, out var at)) return;
        if (at.Host != home.Host || !at.Fragment.StartsWith("#/login")) return;
        // Don't loop if the router rejects the new session, too.
        if (rejected || (DateTime.UtcNow - lastSignIn).TotalSeconds < 30) return;
        try
        {
            var session = await NewSession();
            if (!closed) OpenPage(session);
        }
        // A wrong password must not hammer the router: it locks logins after repeated failures.
        catch (GLException e) { rejected = e.Kind == GLErrorKind.BadLogin; }
    }

    /// <summary>Links to other sites belong in the browser; the router's own pages open in a second window.</summary>
    void OnNewWindow(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var to) || to.Host == home.Host) return;
        if (to.Scheme != Uri.UriSchemeHttp && to.Scheme != Uri.UriSchemeHttps) return;
        e.Handled = true;
        App.OpenUrl(to.AbsoluteUri);
    }

    // ---- Size and position ----

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (settings.WebsiteWindow is not { Length: 5 } s) return;
        // Windows itself moves the window back onto a screen if its monitor is gone.
        var p = new Placement { Length = Marshal.SizeOf<Placement>(), Show = s[4] == 1 ? 3 : 1, Left = s[0], Top = s[1], Right = s[2], Bottom = s[3] };
        SetWindowPlacement(new WindowInteropHelper(this).Handle, ref p);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        var p = new Placement { Length = Marshal.SizeOf<Placement>() };
        if (GetWindowPlacement(new WindowInteropHelper(this).Handle, ref p))
        {
            settings.WebsiteWindow = [p.Left, p.Top, p.Right, p.Bottom, WindowState == WindowState.Maximized ? 1 : 0];
            settings.Save();
        }
        base.OnClosing(e);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Placement { public int Length, Flags, Show, MinX, MinY, MaxX, MaxY, Left, Top, Right, Bottom; }
    [DllImport("user32")] static extern bool GetWindowPlacement(IntPtr h, ref Placement p);
    [DllImport("user32")] static extern bool SetWindowPlacement(IntPtr h, ref Placement p);
}
