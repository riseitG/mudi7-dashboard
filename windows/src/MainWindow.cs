using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static MudiTray.Ui;

namespace MudiTray;

public enum Tab { Overview, Cellular, Devices, SMS, Settings }

/// <summary>
/// The window. It opens above the taskbar until the user drags it elsewhere by its header, and stays open until
/// it is closed. A tab is rebuilt from the store whenever something changes, but never
/// while the user is typing, clicking or has a menu open; the change then waits for the next tick.
/// </summary>
public sealed partial class MainWindow : Window
{
    readonly RouterStore store;
    readonly ContentControl header = new() { Focusable = false }, banner = new() { Focusable = false }, footer = new() { Focusable = false }, tabs = new() { Focusable = false };
    readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new(14, 12, 14, 14), Focusable = false };
    readonly Grid overlay = new() { Visibility = Visibility.Collapsed };
    readonly DockPanel body = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    Tab tab = Tab.Overview;
    bool dirty = true, quitting;
    DateTime messageSince;
    string? shownMessage;
    TaskCompletionSource<bool>? question;

    public event Action? QuitRequested, IconStyleChanged;

    public MainWindow(RouterStore store)
    {
        this.store = store;
        Title = "MudiTray";
        Width = 400;
        Height = 660;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        this.Res(BackgroundProperty, "Back").Res(ForegroundProperty, "Text");

        var close = Flat("\uE711", Hide, "Close (MudiTray keeps running in the taskbar)").Margin(0, 0, 8);
        DockPanel.SetDock(close, Dock.Right);
        // The background makes the empty parts of the header react to the mouse, too.
        var titleBar = new DockPanel { Background = Brushes.Transparent, Children = { close, header } };
        titleBar.MouseLeftButtonDown += (_, _) => Drag();
        DockPanel.SetDock(titleBar, Dock.Top);
        DockPanel.SetDock(tabs, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(banner, Dock.Bottom);
        body.Children.Add(titleBar);
        body.Children.Add(tabs);
        body.Children.Add(footer);
        body.Children.Add(banner);
        body.Children.Add(scroll);
        Content = new Grid { Children = { body, overlay } }.Res(Panel.BackgroundProperty, "Back");

        settingsButton = Flat("\uE713", () => ShowTab(tab == Tab.Settings ? Tab.Overview : Tab.Settings), "Settings");
        tab = store.HasPassword ? Tab.Overview : Tab.Settings;
        BuildTabs();
        Rebuild();
        store.Changed += () => { dirty = true; if (IsVisible) Tick(); };
        timer.Tick += (_, _) => Tick();
        IsVisibleChanged += (_, _) => timer.IsEnabled = IsVisible;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || Mouse.Captured != null) return;
            e.Handled = true;
            if (question != null) Answer(false); else Hide();
        };
    }

    // ---- Window ----

    public void Toggle()
    {
        if (IsVisible) Hide(); else Open();
    }

    public void Open()
    {
        if (quitting) return;
        var h = new WindowInteropHelper(this).EnsureHandle();
        if (store.Settings is { WindowX: { } x, WindowY: { } y })
        {
            if (!IsVisible) SetWindowPos(h, 0, x, y, 0, 0, 0x15);   // keep size, z-order and focus
        }
        else
        {
            var area = SystemParameters.WorkArea;
            Height = Math.Min(Height, area.Height - 24);
            Left = area.Left > 0 ? area.Left + 12 : area.Right - Width - 12;
            Top = area.Top > 0 ? area.Top + 12 : area.Bottom - Height - 12;
        }
        dirty = true;
        Tick();
        Show();
        Fit(onlyGrow: false);
        KeepOnScreen();
        Activate();
        SetForegroundWindow(h);
    }

    bool Moved => store.Settings.WindowX != null;

    /// <summary>Moves the window with the mouse and remembers where it was dropped.</summary>
    void Drag()
    {
        var (left, top) = (Left, Top);
        DragMove();   // returns when the button is released
        if ((left, top) == (Left, Top) || !GetWindowRect(new WindowInteropHelper(this).Handle, out var r)) return;
        // In pixels, because WPF's units depend on the scaling of the monitor the window is on.
        (store.Settings.WindowX, store.Settings.WindowY) = (r.Left, r.Top);
        store.Settings.Save();
    }

    /// <summary>The work area of the monitor the window is on, or of the nearest one.</summary>
    Rect ScreenArea()
    {
        var a = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        return new(a.X / dpi.DpiScaleX, a.Y / dpi.DpiScaleY, a.Width / dpi.DpiScaleX, a.Height / dpi.DpiScaleY);
    }

    /// <summary>Brings the window back if its monitor is gone or has become smaller.</summary>
    void KeepOnScreen()
    {
        var area = ScreenArea();
        Left = Math.Max(area.Left, Math.Min(Left, area.Right - ActualWidth));
        Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - ActualHeight));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 only closes the window; Quit ends the app.
        if (!quitting && Application.Current?.Dispatcher.HasShutdownStarted == false && IsVisible && Left > -5000) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }

    void Quit() { quitting = true; QuitRequested?.Invoke(); }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        SetWindowLongPtrW(h, -20, GetWindowLongPtrW(h, -20) | 0x80);   // tool window: not in Alt+Tab
        var round = 2;
        DwmSetWindowAttribute(h, 33, ref round, 4);
        HwndSource.FromHwnd(h)!.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
        {
            if (msg == 0x0312) { Toggle(); handled = true; }
            return IntPtr.Zero;
        });
        ThemeChanged();
    }

    public void ThemeChanged()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        var dark = Theme.Dark ? 1 : 0;
        DwmSetWindowAttribute(h, 20, ref dark, 4);
    }

    /// <summary>Ctrl+Alt+Shift+M. Plain Ctrl+Alt+M would swallow AltGr+M, which types "µ" on German keyboards.</summary>
    public void RegisterHotkey()
    {
        var h = new WindowInteropHelper(this).EnsureHandle();
        UnregisterHotKey(h, 1);
        if (store.Settings.Hotkey && !RegisterHotKey(h, 1, 0x4007, 0x4D))
            store.Say("Ctrl+Alt+Shift+M is already used by another program.", true);
    }

    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out PixelRect r);
    struct PixelRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32")] static extern nint GetWindowLongPtrW(IntPtr h, int index);
    [DllImport("user32")] static extern nint SetWindowLongPtrW(IntPtr h, int index, nint value);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    // ---- Updating ----

    void Tick()
    {
        BuildFooter();
        if (store.Message?.Text != shownMessage) { shownMessage = store.Message?.Text; messageSince = DateTime.UtcNow; dirty = true; }
        if (shownMessage != null && (DateTime.UtcNow - messageSince).TotalSeconds > 8) { store.ClearMessage(); return; }
        if (dirty && !Busy()) Rebuild();
    }

    bool Busy() => Mouse.LeftButton == MouseButtonState.Pressed || Mouse.Captured != null ||
        (Keyboard.FocusedElement is TextBox or PasswordBox && Keyboard.FocusedElement != deviceSearch && scroll.IsKeyboardFocusWithin);

    static IEnumerable<Control> Focusables(DependencyObject root)
    {
        foreach (var o in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (o is ButtonBase or TextBox or PasswordBox or ComboBox) yield return (Control)o;
            else foreach (var c in Focusables(o)) yield return c;
        }
    }

    void Rebuild()
    {
        dirty = false;
        BuildHeader();
        BuildBanner();
        if (tab == Tab.Devices && scroll.Content != null && scroll.Content == devicesRoot) { FillDevices(); return; }

        // Keep the scroll position and the keyboard focus across the rebuild.
        var focus = scroll.IsKeyboardFocusWithin && scroll.Content is DependencyObject old
            ? Focusables(old).ToList().FindIndex(c => c.IsKeyboardFocusWithin) : -1;
        var offset = scroll.VerticalOffset;
        scroll.Content = tab switch
        {
            Tab.Overview => OverviewTab(),
            Tab.Cellular => CellularTab(),
            Tab.Devices => DevicesTab(),
            Tab.SMS => SmsTab(),
            _ => SettingsTab(),
        };
        scroll.UpdateLayout();
        RestoreFocus((FrameworkElement)scroll.Content, focus);
        scroll.ScrollToVerticalOffset(offset);
        scroll.UpdateLayout();   // scrolling is queued; apply it before anything reads the offset again
        Fit(onlyGrow: true);
    }

    /// <summary>Focuses a rebuilt control without scrolling to it, which WPF would otherwise do.</summary>
    static void RestoreFocus(FrameworkElement root, int index)
    {
        if (index < 0) return;
        RequestBringIntoViewEventHandler stay = (_, e) => e.Handled = true;
        root.RequestBringIntoView += stay;
        Focusables(root).ElementAtOrDefault(index)?.Focus();
        root.RequestBringIntoView -= stay;
    }

    public void ShowTab(Tab t)
    {
        tab = t;
        BuildTabs();
        scroll.Content = null;
        Rebuild();
        scroll.ScrollToTop();
        Fit(onlyGrow: false);
    }

    /// <summary>Starts an action from the UI; its result reaches the user through the store.</summary>
    async void Do(Func<Task> action)
    {
        try { await action(); }
        catch (Exception e) { App.LogError(e); store.Say("Failed: " + e.Message, true); }
    }

    // ---- Frame ----

    bool HasTab(Tab t) => t switch
    {
        Tab.Cellular => store.Shows(Section.Cellular),
        Tab.Devices => store.Shows(Section.Devices),
        Tab.SMS => store.Shows(Section.Sms),
        _ => true,
    };

    /// <summary>With only the overview left there is no tab bar; the footer then has a settings button.</summary>
    void BuildTabs()
    {
        var shown = Enum.GetValues<Tab>().Where(HasTab).ToList();
        if (!shown.Contains(tab)) tab = Tab.Overview;
        var bar = shown.Count > 2;
        tabs.Content = bar ? Segments(shown.Select(t => (t.ToString(), t)), tab, ShowTab).Margin(14, 0, 14, 8) : null;
        settingsButton.Visibility = bar ? Visibility.Collapsed : Visibility.Visible;
        settingsButton.Content = Icon(tab == Tab.Settings ? "\uE72B" : "\uE713");
        settingsButton.Tip(tab == Tab.Settings ? "Back" : "Settings");
    }

    /// <summary>
    /// Makes the window as tall as its content, if the screen allows. While a tab is open it only grows, so that
    /// connections that come and go don't make it jump.
    /// </summary>
    void Fit(bool onlyGrow)
    {
        if (!IsVisible || SizeToContent != SizeToContent.Manual) return;
        UpdateLayout();
        var area = ScreenArea();
        var wanted = Math.Clamp(Math.Ceiling(ActualHeight - scroll.ViewportHeight + scroll.ExtentHeight), 320, Math.Min(960, area.Height - 24));
        if (Math.Abs(wanted - Height) < 1 || (onlyGrow && wanted < Height)) return;
        Height = wanted;
        // Above the taskbar it grows upwards; once moved, its top stays put unless the bottom would leave the screen.
        if (Moved) Top = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
        else if (area.Top <= 0) Top = area.Bottom - Height - 12;
    }

    void BuildHeader()
    {
        var s = store.Snap;
        var color = !store.Reachable ? "Bad" : store.Error != null || !s.Online ? "Warn" : "Good";
        var status = store.Error ?? (store.LastUpdate is null ? "Connecting…" :
            (s.ActiveUplink is { } up ? "Online via " + up.Pretty : "No internet") + (s.Uptime is { } u ? " · up " + Fmt.Duration(u) : ""));
        var name = s.Model is null || s.Model.Contains("E5800") ? "Mudi 7" : s.Model.Replace("GL.iNet ", "");
        var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Margin = new(0, 5, 6, 0), VerticalAlignment = VerticalAlignment.Top }
            .Res(System.Windows.Shapes.Shape.FillProperty, color);
        var line = new DockPanel { Children = { dot, Note(status) } };
        StackPanel? battery = s.Battery is { } b
            ? H(5, s.Charging == true ? Icon("\uE945", "Good", 13) : null, Text($"{b}%", b <= 20 && s.Charging != true ? "Bad" : "Text", 14, true)) : null;
        if (battery != null) battery.ToolTip = s.Charging == true ? "Mudi battery, charging" : "Mudi battery";
        header.Content = Split(V(1, Text(name, size: 16, bold: true), line), battery).Margin(16, 12, 16, 10);
    }

    void BuildBanner()
    {
        banner.Content = store.Message is not { } m ? null : new Border
        {
            BorderThickness = new(0, 1, 0, 0), Padding = new(14, 6, 8, 6),
            Child = Split(new DockPanel { Children = { Icon(m.Failed ? "\uE7BA" : "\uE73E", m.Failed ? "Warn" : "Good").Margin(0, 0, 8), Note(m.Text, "Text") } },
                Flat("\uE711", store.ClearMessage, "Dismiss")),
        }.Res(Border.BackgroundProperty, "Card").Res(Border.BorderBrushProperty, "Line");
    }

    TextBlock? updated;
    Button? rebootButton, refreshButton;
    readonly Button settingsButton;

    void BuildFooter()
    {
        if (updated is null)
        {
            updated = Text("", "Text2", 11.5);
            refreshButton = Flat("\uE72C", () => Do(store.RefreshNow), "Refresh now");
            rebootButton = Flat("\uE777", async () =>
            {
                if (await Ask("Reboot the Mudi?", "Everyone connected loses internet for about a minute.", "Reboot")) Do(store.Reboot);
            }, "Reboot the Mudi");
            footer.Content = new Border
            {
                BorderThickness = new(0, 1, 0, 0), Padding = new(8, 5, 8, 5),
                Child = Split(H(4, refreshButton, updated), H(2, settingsButton,
                    Flat("\uE774", () => App.OpenUrl(GLClient.BaseUrl(store.Settings.Host)), "Open the Mudi admin page"),
                    rebootButton, Flat("\uE7E8", Quit, "Quit MudiTray"))),
            }.Res(Border.BorderBrushProperty, "Line");
        }
        updated.Text = store.Loading ? "Updating…" :
            store.LastUpdate is { } t ? $"Updated {Math.Max(0, (int)(DateTime.UtcNow - t).TotalSeconds)}s ago" : "Not updated yet";
        refreshButton!.IsEnabled = !store.Loading || refreshButton.IsKeyboardFocused;
        rebootButton!.IsEnabled = store.Reachable && store.HasPassword;
    }

    // ---- Confirmation ----

    /// <summary>Asks inside the window instead of in a separate dialog.</summary>
    Task<bool> Ask(string title, string text, string ok)
    {
        Answer(false);
        question = new();
        var yes = Btn(ok, () => Answer(true));
        var no = Btn("Cancel", () => Answer(false));
        overlay.Children.Clear();
        overlay.Res(Panel.BackgroundProperty, "Shade");
        overlay.Children.Add(new Border
        {
            CornerRadius = new(8), BorderThickness = new(1), Padding = new(18), Margin = new(24), VerticalAlignment = VerticalAlignment.Center,
            Child = V(10, Text(title, size: 15, bold: true, wrap: true), Text(text, "Text2", wrap: true), H(8, yes, no).Margin(0, 6)),
        }.Res(Border.BackgroundProperty, "Card").Res(Border.BorderBrushProperty, "Line"));
        KeyboardNavigation.SetTabNavigation(overlay, KeyboardNavigationMode.Cycle);
        overlay.Visibility = Visibility.Visible;
        no.Focus();   // Enter on a surprise dialog must not confirm it
        return question.Task;
    }

    void Answer(bool yes)
    {
        overlay.Visibility = Visibility.Collapsed;
        var q = question;
        question = null;
        q?.TrySetResult(yes);
    }
}
