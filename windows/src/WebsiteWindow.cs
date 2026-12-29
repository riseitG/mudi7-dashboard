using System.ComponentModel;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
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
    bool signingIn, closed;
    DateTime lastSignIn;

    /// <summary>The router can't be reached or did not accept the password. Carries the text for the user.</summary>
    public event Action<string>? SignInFailed;

    public WebsiteWindow(Settings settings)
    {
        this.settings = settings;
        home = settings.Home;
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
        if (!await Reachable())
        {
            if (!closed) SignInFailed?.Invoke($"No answer from {home.Authority}. Is this PC connected to the Mudi?");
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
            web.CoreWebView2.SourceChanged += async (_, _) => await SignIn();
            web.CoreWebView2.Navigate(home.AbsoluteUri);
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

    async Task<bool> Reachable()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        using var tcp = new TcpClient();
        try { await tcp.ConnectAsync(home.DnsSafeHost, home.Port, limit.Token); return true; }
        catch (Exception e) when (e is SocketException or OperationCanceledException) { return false; }
    }

    // ---- Signing in ----

    bool AtLogin => !closed && Uri.TryCreate(web.CoreWebView2.Source, UriKind.Absolute, out var at)
        && at.Authority == home.Authority && at.Fragment.StartsWith("#/login");

    /// <summary>Fills in the page's login form. False while the form isn't there yet.</summary>
    const string FillForm = """
        (password => {
            const fields = document.querySelectorAll('input[type=password]');
            const button = document.querySelector('.login-btn button');
            if (fields.length !== 1 || !button) return false;
            fields[0].value = password;
            fields[0].dispatchEvent(new Event('input', { bubbles: true }));
            setTimeout(() => button.click(), 100);
            return true;
        })
        """;

    /// <summary>Runs when the page shows its login form: at the start, and whenever the session has expired.</summary>
    async Task SignIn()
    {
        // Straight back at the form after signing in: leave it to the user instead of looping.
        if (signingIn || !AtLogin || (DateTime.UtcNow - lastSignIn).TotalSeconds < 30) return;
        signingIn = true;
        try
        {
            var script = $"{FillForm}({JsonSerializer.Serialize(Credentials.Password)})";
            var filled = false;
            for (var i = 0; i < 40 && AtLogin && !filled; i++)
            {
                filled = await web.CoreWebView2.ExecuteScriptAsync(script) == "true";
                if (!filled) await Task.Delay(250);
            }
            // Without the form, for example after a firmware update, the user can still sign in on the page.
            if (!filled) return;
            lastSignIn = DateTime.UtcNow;
            for (var i = 0; i < 32 && AtLogin; i++) await Task.Delay(250);
            // Only one try: the router blocks logins for a while after several wrong passwords.
            if (AtLogin) SignInFailed?.Invoke("The router did not accept the password.");
        }
        catch (Exception e) { App.LogError(e); }
        finally { signingIn = false; }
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
