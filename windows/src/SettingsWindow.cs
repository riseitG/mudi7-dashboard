using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static MudiTray.Ui;

namespace MudiTray;

/// <summary>Router login, icon, notifications and start with Windows. Opened from the icon's menu.</summary>
public sealed class SettingsWindow : Window
{
    readonly RouterStore store;
    readonly TextBox host, user;
    readonly PasswordBox password = new() { Width = 190, FontSize = 13 };
    readonly TextBlock status = Note("");
    readonly Button save;

    /// <summary>The login was saved and works.</summary>
    public event Action? Connected;
    public event Action? IconChanged, HotkeyChanged;

    public SettingsWindow(RouterStore store)
    {
        this.store = store;
        var set = store.Settings;
        Title = "MudiTray settings";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        this.Res(BackgroundProperty, "Back").Res(ForegroundProperty, "Text");

        host = Input("Address", set.Host);
        user = Input("Username", set.Username);
        System.Windows.Automation.AutomationProperties.SetName(password, "Password");
        save = Btn("Save and connect", Save);
        save.IsDefault = true;
        if (!store.HasPassword) status.Text = "Use the password of the Mudi's web admin page.";

        // The saved connection stays selectable while it is not in use.
        var bands = store.Snap.Cells.Select(c => c.Band).Append(set.Band).OfType<string>().Distinct();
        var newDevices = SwitchRow("New device joins", set.NotifyNewDevices, v => { set.NotifyNewDevices = v; set.Save(); });
        newDevices.IsEnabled = set.Notify;

        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new(14), Focusable = false,
            Content = V(10,
                Card("Router", "\uE839",
                    Split(Text("Address"), host), Split(Text("Username"), user), Split(Text("Password"), password),
                    save, status,
                    Note((store.HasPassword ? "Leave the password empty to keep the saved one. " : "") + "It is stored in Windows Credential Manager.")),
                Card("Taskbar icon", "\uE90C",
                    Split(Text("Icon shows"), Combo("Icon shows", [("Signal and battery", IconStyle.SignalAndBattery), ("Signal", IconStyle.Signal), ("Battery %", IconStyle.BatteryPercent)],
                        set.Icon, v => { set.Icon = v; set.Save(); IconChanged?.Invoke(); })),
                    Split(Text("Signal of"), Combo("Signal of", bands.Select(b => (b, (string?)b)).Prepend(("Main connection", null)), set.Band, store.ShowBand)),
                    Split(Text("Refresh every"), Combo("Refresh every", new double[] { 2, 5, 10, 30, 60 }.Select(v => ($"{v:0} s", v)), set.Interval, v => { set.Interval = v; set.Save(); })),
                    Note("Windows hides new icons behind the ^ arrow. Drag it onto the taskbar to keep it visible.")),
                Card("Notifications", "\uEA8F",
                    SwitchRow("Notifications", set.Notify, v => { set.Notify = v; set.Save(); newDevices.IsEnabled = v; }),
                    newDevices,
                    Note("Low or full battery, lost internet and SIM changes.")),
                Card("Windows", "\uE770",
                    SwitchRow("Start with Windows", Autostart.Enabled, v => Autostart.Enabled = v),
                    SwitchRow("Ctrl+Alt+Shift+M opens the admin page", set.Hotkey, v => { set.Hotkey = v; set.Save(); HotkeyChanged?.Invoke(); }))),
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && Mouse.Captured is null) { e.Handled = true; Close(); } };
        Loaded += (_, _) => { if (!store.HasPassword) password.Focus(); };
    }

    void Show(string text, string color)
    {
        status.Text = text;
        status.Res(TextBlock.ForegroundProperty, color);
    }

    async void Save()
    {
        if (password.Password == "" && !store.HasPassword) { Show("Enter the Mudi's admin password.", "Bad"); return; }
        save.IsEnabled = false;
        Show("Connecting…", "Text2");
        try
        {
            var error = await store.Configure(host.Text, user.Text, password.Password);
            if (error is null) { password.Clear(); Show("Connected to the Mudi.", "Good"); Connected?.Invoke(); }
            else Show(error, "Bad");
        }
        catch (Exception e) { App.LogError(e); Show("Failed: " + e.Message, "Bad"); }
        finally { save.IsEnabled = true; }
    }
}
