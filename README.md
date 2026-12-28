# Touchpad Tray

by Lumiera

Turn your laptop's touchpad on or off from the Windows system tray. Made for laptops that have no touchpad key.

- **Click the tray icon** to turn the touchpad off or on. The icon gets a red line when it is off.
- **Ctrl+Alt+F9** does the same, so you can turn the touchpad back on without a mouse. If another app already uses that shortcut, the menu shows the one used instead.
- **Right-click** for *Start with Windows* and touchpad settings.
- No admin rights, no background service, no network access.

## Download

Get the latest `touchpad-tray-v...` release from [lumiera-releases](https://github.com/fanferly/lumiera-releases/releases), where all Lumiera apps are published.

| File | Use |
| --- | --- |
| `TouchpadTray-Setup.exe` | Installer, for your account only. Remove it from Settings > Apps. |
| `TouchpadTray.exe` | Portable. Put it anywhere and run it. |

The files are not code-signed, so SmartScreen may show a warning the first time.

## Requirements

Windows 10 or 11 with a **precision touchpad**, from any laptop brand. To check, open Windows touchpad settings: on Windows 10 it says "Your PC has a precision touchpad". Older touchpads that use their own Synaptics or ELAN driver are not supported.

## How it works

Windows has a built-in shortcut for precision touchpads, Ctrl+Win+F24. No keyboard has an F24 key, so the app sends it for you, then reads the registry to check that the state changed. It does not disable any driver or device.

If a window running as administrator is in front, Windows blocks the simulated keys. Click the desktop first, then try again.

## Build

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

This uses the C# compiler that comes with Windows. The results are in `dist\`.

## License

[MIT](LICENSE). The Lumiera name and logo are not covered by the license.
