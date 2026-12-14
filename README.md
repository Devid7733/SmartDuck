<img src="assets/SmartDuck.png" width="80" alt="SmartDuck mallard with three descending volume bars on its wing">

# SmartDuck

SmartDuck is a Windows tray app that lowers a music player's volume when another app plays audio above a threshold. After the audio goes quiet, SmartDuck fades the music back to its previous level.

## Installing

- **Microsoft Store:** Install directly from the [SmartDuck Microsoft Store page](https://apps.microsoft.com/detail/9N5TZM25XJX6).
- **Standalone Installer:** Run `SmartDuck-Setup.exe` to install for your Windows account. The installer also turns off Windows automatic call volume reduction so it does not conflict with SmartDuck, and restores your previous setting on uninstall.

## Using SmartDuck

Choose your music player under **Target App** and a sound profile under **Preset**. Both settings are also available by right-clicking the tray icon, and both dropdowns support keyboard navigation. **Pause** restores the music volume immediately.

SmartDuck monitors the default multimedia playback device and automatically follows your Windows light or dark theme. When music and calls both run in a browser, use separate browser applications so SmartDuck can distinguish the music player from the call.

New installations start with **Balanced**. SmartDuck checks playback every 25 ms by default. When the same unmuted audio session reaches the 8% threshold on three consecutive checks, the music fades to 30% of its previous level over 200 ms. After 1.5 seconds of quiet, it fades back over 1.5 seconds. Set the return delay to zero to start that fade immediately. Existing configurations keep their saved fade times.

Changing the music app's volume in Windows Volume Mixer gives you control of that session for the rest of the current cycle. The next cycle starts from your new level. When you switch playback devices, SmartDuck tries to restore the previous session immediately. If it is unavailable, SmartDuck retries when that same session returns, provided the volume still matches its last adjustment.

## Building on Windows

From a checkout with .NET Framework 4.8 installed, run this command in PowerShell.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

The build produces the standalone app and installer in `dist\`. Run `dist\SmartDuck.exe` to try the app directly, or use `dist\SmartDuck-Setup.exe` to test the installer.

To also package `dist\SmartDuck.msix` (requires Windows SDK `makeappx.exe` and `makepri.exe`):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build-msix.ps1
```

Run the audio regression tests with simulated mixer sessions and a controlled clock. They leave Windows audio settings untouched.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\run-audio-tests.ps1
```

## Project files

| File | Purpose |
| --- | --- |
| `SmartDuck.cs` | Windows Forms interface, tray controls, and audio monitoring |
| `SmartDuckSetup.cs` | Per-user setup wizard and uninstaller |
| `build.ps1` | Compiles `SmartDuck.exe` and `SmartDuck-Setup.exe` into `dist\` |
| `build-msix.ps1` | Packages `dist\SmartDuck.msix` for Microsoft Store distribution |
| `msix/AppxManifest.xml` | MSIX package manifest and Store identity metadata |
| `tests/` | Simulated WASAPI audio regression tests and runner script |
| `assets/default-config.json` | Factory settings bundled in the installer |
| `assets/SmartDuck.png` | Source artwork for the app icon |
| `SmartDuck.ico` | Multi-resolution Windows icon for the app, installer, and shortcuts |
| `PRIVACY.md` | Privacy policy for SmartDuck |

The running app saves preferences in `config.json` beside its executable (or in `%LOCALAPPDATA%\SmartDuck\config.json` for Microsoft Store installs). The build always packages the defaults from `assets/`.

## License

SmartDuck is available under the [MIT License](LICENSE).
