# MudiTray

A Windows tray app for the **GL.iNet Mudi 7 (GL-E5800)** 5G travel router. It is a Windows port of the macOS menu bar app [avidan/mudi-bar](https://github.com/avidan/mudi-bar), rewritten in C# and WPF.

It talks to the router's local JSON-RPC API (`http://192.168.8.1/rpc`). There is no cloud service and nothing to install on the router. The original was tested against firmware 4.10.4.

<p align="center">
  <img src="screenshots/mudi-compact.png" width="270" alt="Default view">
  <img src="screenshots/mudi-dark-cellular.png" width="270" alt="Cellular tab, dark mode">
  <img src="screenshots/mudi-devices.png" width="270" alt="Devices tab">
</p>
<p align="center"><sub>Screenshots use the built-in sample data.</sub></p>

## Start

1. Run `build\MudiTray.exe`. It needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Enter the Mudi's admin password under **Settings** and choose **Save and connect**. The password is stored in Windows Credential Manager.
3. Windows hides new tray icons behind the **^** arrow. Drag the icon onto the taskbar to keep it visible.

Left-click the icon to open the window, right-click for the menu. `MudiTray.exe --demo` shows sample data without a router.

## Features

The window shows the cellular connection, network and system by default. You can switch every part on or off under **Settings → Show in this window**.

- **Tray icon:** signal bars and battery level, or the battery percentage. The tooltip shows carrier, network type, RSRP, speed and battery.
- **Overview:** signal values of every radio connection (choose which one is shown large, for example the 5G band), SIM switching, throughput, battery, Wi-Fi switches with join QR codes, AdGuard Home, Tailscale, VPN clients, system status.
- **Cellular:** signal finder with tone, 7-day signal history, data usage and monthly caps, speed test, SIM auto-failover, band lock.
- **Devices:** live and total data, rename, block and unblock.
- **SMS:** inbox for both SIMs, copy a verification code, delete.
- **Notifications:** battery, lost internet, SIM failover, data caps, new devices, new messages.
- **Windows:** light and dark mode, start with Windows, `Ctrl+Alt+Shift+M` opens the window.

## Build

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
.\build.ps1                 # build\MudiTray.exe
.\build.ps1 -SelfContained  # also runs on PCs without .NET
```

`MudiTray.exe --render out.png [--dark]` writes one screenshot per tab from the sample data.

## Files

Settings and the signal history are in `%APPDATA%\MudiTray`. **Settings → Diagnostics** exports the router's raw answers with passwords, keys, SIM numbers and message texts removed.

## Credits

Based on [MudiBar](https://github.com/avidan/mudi-bar) by Avidan Ross, which lists its own API sources. QR codes by [QRCoder](https://github.com/codebude/QRCoder). Not affiliated with GL.iNet.

MIT. See [LICENSE](LICENSE).
