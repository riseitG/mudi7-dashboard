using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace MudiTray;

/// <summary>Colors as application resources ("M.*"), so a light/dark change applies without rebuilding the UI.</summary>
public static class Theme
{
    public static bool Dark { get; private set; }

    static bool UsesLight(string value) =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", value, 1) is not 0;

    /// <summary>The taskbar has its own light/dark setting, separate from apps.</summary>
    public static bool TaskbarDark => !UsesLight("SystemUsesLightTheme");

    public static void Apply(bool? forceDark = null)
    {
        Dark = forceDark ?? !UsesLight("AppsUseLightTheme");
        var app = Application.Current;
        app.ThemeMode = Dark ? ThemeMode.Dark : ThemeMode.Light;

        void Set(string key, string light, string dark)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Dark ? dark : light));
            b.Freeze();
            app.Resources["M." + key] = b;
        }
        Set("Back", "#F3F3F3", "#202020");
        Set("Card", "#FFFFFF", "#2B2B2B");
        Set("Inset", "#F5F5F5", "#343434");
        Set("Line", "#E2E2E2", "#3D3D3D");
        Set("Hover", "#14000000", "#18FFFFFF");
        Set("Track", "#D6D6D6", "#4A4A4A");
        Set("Text", "#191919", "#EFEFEF");
        Set("Text2", "#5F5F5F", "#A8A8A8");
        Set("Good", "#0A7D1C", "#53C556");
        Set("Warn", "#A65300", "#FBB315");
        Set("Bad", "#C42B2B", "#FF7B78");
        Set("Series1", "#257DE0", "#338CED");
        Set("Series2", "#F47230", "#E76624");
        Set("OnAccent", "#FFFFFF", "#000000");
        Set("Shade", "#66000000", "#99000000");
        var accent = new SolidColorBrush(Dark ? SystemColors.AccentColorLight2 : SystemColors.AccentColorDark1);
        accent.Freeze();
        app.Resources["M.Accent"] = accent;
    }

    public static void LoadStyles()
    {
        var d = (ResourceDictionary)XamlReader.Parse(Styles);
        Application.Current.Resources.MergedDictionaries.Add(d);
    }

    const string Focus = """
        <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="F" Property="BorderBrush" Value="{DynamicResource M.Text}"/></Trigger>
        """;

    const string Styles = $$"""
    <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
      <Style x:Key="S.Switch" TargetType="CheckBox">
        <Setter Property="Cursor" Value="Hand"/><Setter Property="FocusVisualStyle" Value="{x:Null}"/>
        <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="CheckBox">
          <Border x:Name="F" BorderThickness="1" BorderBrush="Transparent" CornerRadius="12" Padding="2" Background="Transparent">
            <Border x:Name="T" Width="38" Height="20" CornerRadius="10" BorderThickness="1" BorderBrush="{DynamicResource M.Text2}" Background="Transparent">
              <Ellipse x:Name="K" Width="10" Height="10" HorizontalAlignment="Left" Margin="4,0" Fill="{DynamicResource M.Text2}"/>
            </Border>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="T" Property="Background" Value="{DynamicResource M.Accent}"/>
              <Setter TargetName="T" Property="BorderBrush" Value="{DynamicResource M.Accent}"/>
              <Setter TargetName="K" Property="HorizontalAlignment" Value="Right"/>
              <Setter TargetName="K" Property="Fill" Value="{DynamicResource M.OnAccent}"/>
            </Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="T" Property="Opacity" Value="0.4"/></Trigger>
            {{Focus}}
          </ControlTemplate.Triggers>
        </ControlTemplate></Setter.Value></Setter>
      </Style>
      <Style x:Key="S.Segment" TargetType="RadioButton">
        <Setter Property="Cursor" Value="Hand"/><Setter Property="FocusVisualStyle" Value="{x:Null}"/>
        <Setter Property="Foreground" Value="{DynamicResource M.Text2}"/>
        <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="RadioButton">
          <Border x:Name="F" BorderThickness="1" BorderBrush="Transparent" CornerRadius="5" Padding="6,4" Background="Transparent">
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="F" Property="Background" Value="{DynamicResource M.Hover}"/></Trigger>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="F" Property="Background" Value="{DynamicResource M.Accent}"/>
              <Setter Property="Foreground" Value="{DynamicResource M.OnAccent}"/>
            </Trigger>
            {{Focus}}
          </ControlTemplate.Triggers>
        </ControlTemplate></Setter.Value></Setter>
      </Style>
      <Style x:Key="S.Flat" TargetType="Button">
        <Setter Property="Cursor" Value="Hand"/><Setter Property="FocusVisualStyle" Value="{x:Null}"/>
        <Setter Property="Foreground" Value="{DynamicResource M.Text2}"/><Setter Property="Padding" Value="6"/>
        <Setter Property="HorizontalContentAlignment" Value="Center"/>
        <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button">
          <Border x:Name="F" BorderThickness="1" BorderBrush="Transparent" CornerRadius="5" Padding="{TemplateBinding Padding}" Background="Transparent">
            <ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="F" Property="Background" Value="{DynamicResource M.Hover}"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="F" Property="Opacity" Value="0.4"/></Trigger>
            {{Focus}}
          </ControlTemplate.Triggers>
        </ControlTemplate></Setter.Value></Setter>
      </Style>
      <Style x:Key="S.Chip" TargetType="CheckBox">
        <Setter Property="Cursor" Value="Hand"/><Setter Property="FocusVisualStyle" Value="{x:Null}"/>
        <Setter Property="Foreground" Value="{DynamicResource M.Text}"/><Setter Property="Margin" Value="0,0,4,4"/>
        <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="CheckBox">
          <Border x:Name="F" BorderThickness="1" BorderBrush="Transparent" CornerRadius="10" Padding="8,2" Background="{DynamicResource M.Inset}">
            <ContentPresenter HorizontalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="F" Property="Background" Value="{DynamicResource M.Accent}"/>
              <Setter Property="Foreground" Value="{DynamicResource M.OnAccent}"/>
            </Trigger>
            {{Focus}}
          </ControlTemplate.Triggers>
        </ControlTemplate></Setter.Value></Setter>
      </Style>
    </ResourceDictionary>
    """;
}
