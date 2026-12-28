# Mudi 7 admin page as an app

Small apps for the **GL.iNet Mudi 7 (GL-E5800)** 5G travel router, for Windows ([windows/](windows/)) and Android ([android/](android/)). Start one, and the router's own admin page opens, already signed in.

They talk to the router directly (`http://192.168.8.1` by default). There is no cloud service and nothing to install on the router.

On the first start they ask for the router's address and admin password, and again whenever they can't sign in. The password is stored in Windows Credential Manager, or encrypted with a key from the Android Keystore.

GitHub Actions builds both apps on every push and attaches them to the run.

## Windows

Needs Windows 10 or 11 and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0). Windows 10 may also need the [WebView2 runtime](https://developer.microsoft.com/microsoft-edge/webview2/); without it, the admin page opens in the browser.

```powershell
.\windows\build.ps1                 # build\MudiTray.exe, needs the .NET 10 SDK
.\windows\build.ps1 -SelfContained  # also runs on PCs without .NET
```

## Android

Needs Android 8 or later, and the phone has to be in the Mudi's Wi-Fi. Download `Mudi.apk` from the latest [build](https://github.com/riseitG/mudi7-dashboard/actions/workflows/build.yml) (GitHub only offers it when you are signed in), open it on the phone and allow the installation.

To build it yourself, run `gradle assembleRelease` in `android/`; this needs Gradle 9, JDK 17 and the Android SDK.

Android only installs an update if it is signed with the same key as the installed app. The build takes that key from two repository secrets: `ANDROID_KEYSTORE_BASE64` (a PKCS#12 file with the alias `mudi`) and `ANDROID_KEYSTORE_PASSWORD`. Without them, every build gets a throwaway key.

## Credits

Based on [MudiBar](https://github.com/avidan/mudi-bar) by Avidan Ross, which lists its API sources:
[kevinherzig/MudiModem](https://github.com/kevinherzig/MudiModem),
[metril/ha-glinet](https://github.com/metril/ha-glinet),
[decarvalhoe/glinet-e5800-toolkit](https://github.com/decarvalhoe/glinet-e5800-toolkit),
[HarvsG/gli4py](https://github.com/HarvsG/gli4py).
Not affiliated with GL.iNet.

MIT. See [LICENSE](LICENSE).
