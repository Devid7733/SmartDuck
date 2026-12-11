<img src="assets/SmartDuck.png" width="80" alt="SmartDuck mallard with three descending volume bars on its wing">

# SmartDuck

SmartDuck is a Windows tray app that lowers a music player's volume when another app plays audio above a threshold. After the audio goes quiet, SmartDuck fades the music back to its previous level.

## Using SmartDuck

Run `SmartDuck-Setup.exe` to install for your Windows account. Choose your music player under **Target App** and a sound profile under **Preset**. Both settings are also available by right-clicking the tray icon. **Pause** restores the music volume immediately.

SmartDuck monitors the default multimedia playback device. When music and calls both run in a browser, use separate browser applications so SmartDuck can distinguish the music player from the call.

New installations start with **Balanced**. An unmuted app crossing the 8% threshold lowers the music to 30% of its previous level. After 1.5 seconds of quiet, the music begins to fade back up. Set the cooldown to zero to start that fade as soon as the sound drops below the threshold.

## Building on Windows

From a checkout with .NET Framework 4.8 installed, run this command in PowerShell.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

The build produces the standalone app and installer in `dist\`. Run `dist\SmartDuck.exe` to try the app directly, or use `dist\SmartDuck-Setup.exe` to test the installer.

## Project files

| File | Purpose |
| --- | --- |
| `SmartDuck.cs` | Windows Forms interface, tray controls, and audio monitoring |
| `SmartDuckSetup.cs` | Per-user setup wizard and uninstaller |
| `assets/default-config.json` | Factory settings bundled in the installer |
| `assets/SmartDuck.png` | Source artwork for the app icon |
| `SmartDuck.ico` | Multi-resolution Windows icon for the app, installer, and shortcuts |

The running app saves preferences in `config.json` beside its executable. The build always packages the defaults from `assets/`.

## License

SmartDuck is available under the [MIT License](LICENSE).
