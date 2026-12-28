# MudiTray

A small Windows app for the **GL.iNet Mudi 7 (GL-E5800)** 5G travel router. Its taskbar icon shows signal and battery at a glance. A click opens the router's own admin page in a window, already signed in.

It talks to the router directly (`http://192.168.8.1` by default). There is no cloud service and nothing to install on the router.

- **Icon:** signal bars, battery, or both; the tooltip shows carrier, signal, speed and battery.
- **Admin page:** the complete page in a window of its own that remembers its size and position.
- **Notifications:** low or full battery, lost internet, SIM changes, new devices.
- **Settings:** right-click the icon. The password is stored in Windows Credential Manager.

## Install

Needs Windows 10 or 11 and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Windows 10 may also need the [WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/); without it, the admin page opens in the browser.

```powershell
.\windows\build.ps1                 # build\MudiTray.exe, needs the .NET 10 SDK
.\windows\build.ps1 -SelfContained  # also runs on PCs without .NET
```

Run `build\MudiTray.exe` and enter the Mudi's admin password. Windows hides new tray icons behind the **^** arrow; drag the icon onto the taskbar to keep it visible.

GitHub Actions builds the app on every push and attaches it to the run.

## Credits

Based on [MudiBar](https://github.com/avidan/mudi-bar) by Avidan Ross, which lists its API sources:
[kevinherzig/MudiModem](https://github.com/kevinherzig/MudiModem),
[metril/ha-glinet](https://github.com/metril/ha-glinet),
[decarvalhoe/glinet-e5800-toolkit](https://github.com/decarvalhoe/glinet-e5800-toolkit),
[HarvsG/gli4py](https://github.com/HarvsG/gli4py).
Not affiliated with GL.iNet.

MIT. See [LICENSE](LICENSE).
