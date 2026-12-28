using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace MudiTray;

/// <summary>Asks for the router's address and password: on the first start, and when signing in fails.</summary>
public sealed class LoginWindow : Window
{
    readonly Settings settings;
    readonly TextBox host, user;
    readonly PasswordBox password = new();
    readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0xE0, 0x50, 0x50)) };

    /// <summary>The login was saved; it has not been tried yet.</summary>
    public event Action? Saved;

    public LoginWindow(Settings settings, string? message)
    {
        this.settings = settings;
        Title = "Connect to the Mudi";
        Width = 360;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        host = new() { Text = settings.Host };
        user = new() { Text = settings.Username };
        var connect = new Button { Content = "Connect", IsDefault = true, Margin = new(0, 16, 0, 0) };
        connect.Click += (_, _) => Save();
        var panel = new StackPanel { Margin = new(20, 8, 20, 20) };
        Add("Address", host);
        Add("Username", user);
        Add("Password", password);
        panel.Children.Add(new TextBlock
        {
            Text = (Credentials.Password.Length > 0 ? "Leave the password empty to keep the saved one." : "Use the password of the Mudi's admin page.")
                + " It is stored in Windows Credential Manager.",
            TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12, Margin = new(0, 8, 0, 0),
        });
        panel.Children.Add(connect);
        panel.Children.Add(error);
        Content = panel;
        ShowError(message);
        Loaded += (_, _) => password.Focus();

        void Add(string label, Control input)
        {
            AutomationProperties.SetName(input, label);
            panel.Children.Add(new TextBlock { Text = label, Margin = new(0, 10, 0, 4) });
            panel.Children.Add(input);
        }
    }

    void ShowError(string? text)
    {
        error.Text = text ?? "";
        error.Margin = new(0, text is null ? 0 : 12, 0, 0);
    }

    void Save()
    {
        var address = host.Text.Trim();
        if (!GLClient.IsValidHost(address)) { ShowError("That address isn't valid."); return; }
        if (password.Password == "" && Credentials.Password == "") { ShowError("Enter the Mudi's admin password."); return; }
        try { if (password.Password != "") Credentials.Save(user.Text.Trim(), password.Password); }
        catch (System.ComponentModel.Win32Exception e) { ShowError("Couldn't save the password: " + e.Message); return; }
        settings.Host = address;
        settings.Username = user.Text.Trim();
        settings.Save();
        Saved?.Invoke();
    }
}
