# Mudi 7 dashboard for Windows and macOS

A small app for the **GL.iNet Mudi 7 (GL-E5800)** 5G travel router. It sits in the Windows taskbar or the macOS menu bar and shows signal, battery and status at a glance.

It talks to the router's local JSON-RPC API (`http://192.168.8.1/rpc`). There is no cloud service and nothing to install on the router.

| | Windows | macOS |
|---|---|---|
| App | MudiTray | MudiBar |
| Folder | [windows/](windows/) | [macos/](macos/) |
| Written in | C#, WPF | Swift, SwiftUI |
| Needs | Windows 10 or 11, [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) | macOS 14 or later |
| Password stored in | Credential Manager | Keychain |
| Shortcut | Ctrl+Alt+Shift+M | ⌥⌘M |

<p align="center">
  <img src="windows/screenshots/mudi-compact.png" width="270" alt="Default view">
  <img src="windows/screenshots/mudi-dark-cellular.png" width="270" alt="Cellular tab, dark mode">
  <img src="windows/screenshots/mudi-devices.png" width="270" alt="Devices tab">
</p>
<p align="center"><sub>The Windows app with its built-in sample data.</sub></p>

## Features

Both apps have the same features. The window shows the cellular connection, network and system by default. You can switch every part on or off under **Settings → Show in this window**.

- **Overview:** signal values of every radio connection (choose which one is shown large, for example the 5G band), SIM switching, network, system status. Optional: throughput, battery details, Wi-Fi switches with join QR codes, AdGuard Home, Tailscale, VPN clients.
- **Cellular tab:** signal finder with tone, 7-day signal history, data usage and monthly caps, speed test, SIM auto-failover, band lock.
- **Devices tab:** live and total data, rename, block and unblock.
- **SMS tab:** inbox for both SIMs, copy a verification code, delete.
- **Notifications:** battery, lost internet, SIM failover, data caps, new devices, new messages.

## Windows

```powershell
.\windows\build.ps1                 # build\MudiTray.exe, needs the .NET 10 SDK
.\windows\build.ps1 -SelfContained  # also runs on PCs without .NET
```

Run `build\MudiTray.exe` and enter the Mudi's admin password in the settings. Windows hides new tray icons behind the **^** arrow; drag the icon onto the taskbar to keep it visible. Clicking the icon opens and closes the window; it stays open while you work elsewhere, and you can move it by its header. The globe button opens the router's full admin page in a window of its own, already signed in (on Windows 10 this may need the [WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/)). `MudiTray.exe --demo` shows sample data without a router.

## macOS

```bash
./macos/build.sh            # build/MudiBar.app, needs Xcode or Swift 5.10+
./macos/build.sh --install  # also copies it to /Applications and starts it
```

Open the menu bar icon and enter the Mudi's admin password in the settings.

The app is not notarized. If you downloaded it instead of building it, macOS blocks the first start; allow it under **System Settings → Privacy & Security**.

## Development

GitHub Actions builds both apps on every push and runs the macOS tests. The finished apps are attached to each run.

Both apps can write screenshots from sample data: `MudiTray.exe --render out.png [--dark]` and `MudiBar --render out.png`.

If you change how the router's answers are read, change it in both: `windows/src/Snapshot.cs` and `macos/Sources/MudiBar/RouterStore.swift`.

## Credits

The macOS app is [MudiBar](https://github.com/avidan/mudi-bar) by Avidan Ross with changes; the Windows app is a port of it. The original lists its API sources:
[kevinherzig/MudiModem](https://github.com/kevinherzig/MudiModem),
[metril/ha-glinet](https://github.com/metril/ha-glinet),
[decarvalhoe/glinet-e5800-toolkit](https://github.com/decarvalhoe/glinet-e5800-toolkit),
[HarvsG/gli4py](https://github.com/HarvsG/gli4py).
QR codes on Windows by [QRCoder](https://github.com/codebude/QRCoder). Not affiliated with GL.iNet.

MIT. See [LICENSE](LICENSE).
