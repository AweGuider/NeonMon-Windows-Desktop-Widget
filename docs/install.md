# Install, update and uninstall

[Back to the README](../README.md)

## Which download

Each [release](https://github.com/AweGuider/NeonMon-Windows-Desktop-Widget/releases) has these downloads for 64-bit Windows 10/11 (installers from v0.10.0 on):

| Download | Size | .NET |
| --- | --- | --- |
| `NeonMon-<version>-setup.exe` | about 2.5 MB | Needs the [.NET 9 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/9.0) |
| `NeonMon-<version>-standalone-setup.exe` | about 35 MB | Included |
| `NeonMon-<version>.zip` | under 1 MB | Needs the .NET 9 Desktop Runtime |
| `NeonMon-<version>-standalone.zip` | about 45 MB | Included |

The standalone builds need nothing else installed but start a little slower. Without the runtime, the small builds offer the download when they start.

The downloads are not code-signed, so Windows SmartScreen may ask for confirmation the first time: choose **More info → Run anyway**.

## Installer

Installs for your user only, without an admin prompt, into `%LOCALAPPDATA%\Programs\NeonMon`, and can turn on Start with Windows. To update, run the new installer; it closes NeonMon first, and you can switch between the small and standalone installers. Uninstall from **Settings → Apps**; it asks whether to delete your settings and quota history and keeps them unless you choose to delete.

## Zip

Unzip anywhere and run `NeonMon.exe`. To update, close NeonMon and unzip the new version over the old one; your settings are kept.

## Good to know

- **Settings → General → Start with Windows** adds a shortcut to your Startup folder that starts this copy at sign-in. If you move the folder, turn it off and on again.
- Settings are stored in `%LOCALAPPDATA%\NeonMon\settings.json`, notes in `notes.json`, and min-max quest days and weekly results in `quota-history.json` next to it.
- Launching NeonMon again opens the running copy instead of starting a second one, and `NeonMon.exe --exit` closes it.
- To build it yourself, see [CONTRIBUTING.md](../CONTRIBUTING.md).
