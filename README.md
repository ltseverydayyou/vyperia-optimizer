# Vyperia Optimizer

A free, open-source Windows app for reversible tweaks, app debloating, and power controls. All features are available without accounts, ads, subscriptions, or limits on active tweaks.

[Download the latest release](https://gitlab.com/ltseverydayyou/vyperia-optimizer/-/releases/permalink/latest)

## Features

- **115 tweaks and six presets** for Windows, gaming, privacy, browsers, and File Explorer. Search by category or status, review changes, and restore original values from Recovery.
- **150 app entries** covering optional Windows apps, promoted software, and manufacturer utilities. Review selected apps before uninstalling them from the current account. The Reinstall tab can register a remaining local package or open Microsoft Store.
- **Windows provisioning** controls for packages Windows preinstalls when new accounts are created.
- **26 optional feature entries** using Windows servicing to disable or restore components where available.
- **Power plans** for Balanced, Power Saver, High Performance, and Ultimate Performance where Windows exposes their templates. Edit screen and sleep timers, AC and battery power modes, and per-app GPU preferences.
- **Purple by default**, with saved Purple, Mint, Blue, and Rose accent choices.
- **Tray icon** with a styled right-click menu for window controls, power plans, debloating, presets, updates, and Exit.
- **Taskbar shortcuts** for opening Vyperia, reviewing the gaming preset, managing power, debloating, and checking for updates.
- **Optional sign-in actions** to open in the tray and apply a selected plan or eligible preset once when you sign in.
- **Update checker** for releases published to this project. Open the release page to review and download updates.
- **Cleanup tools** to preview eligible temporary files and inspect or empty the Recycle Bin.
- **Startup entries** with command backups, plus network adapter details, a ping test, and DNS-cache clearing.

## Run

Download `Vyperia-Optimizer.exe` and open it on Windows 10 22H2 or Windows 11 with .NET Framework 4.8 or newer.

Vyperia reads your current Windows settings. Select the changes you want and review them before applying. Features labeled **All users** require administrator access. The app can reopen itself as administrator for these operations.

Preferences and original setting backups are stored in `%LOCALAPPDATA%\Vyperia\Optimizer`. Windows usually retains tweaks after a restart. Enable **Run Vyperia at sign-in** in Settings only if you want the app to launch or apply your selected sign-in actions.

### Power

Use the Power page to select an installed plan. If a standard plan is missing, choose a template and use **Add plan**. Windows may expose only Balanced on Modern Standby devices. The AC and battery power-mode controls are available when Windows supports them.

Performance plans may increase heat and battery use. Timer values use minutes, with **0** meaning **Never**. Recovery saves original plan choices, timers, and power modes.

### Debloat and recovery

Removing an app may remove its local data. Reinstall availability depends on Windows and Microsoft Store. Removing provisioning affects future accounts and requires the original packages and any dependencies or licenses to reverse.

Disabling optional Windows features can affect dependent apps and may require a restart. Explorer, Start, browser, and policy changes may need a sign-out or restart. Device capabilities, drivers, Windows editions, and domain or MDM policies affect availability.

## Build

Install the .NET SDK and the .NET Framework 4.8 developer pack on Windows.

```powershell
.\build.ps1
```

The portable executable and checksum are created under `dist\<version>\`.

For a future release, update `<Version>` in `Vyperia.Optimizer.csproj`, build, and publish the executable with a matching version tag such as `v1.0.1`. The update checker compares numeric release versions from this project's latest stable release.

## Open-source references

The settings engine and desktop interface are maintained in this project. Catalog candidates and Windows preference examples were adapted from these MIT-licensed projects.

- [Chris Titus Tech WinUtil](https://github.com/ChrisTitusTech/winutil/blob/74607a0613d817eeb5cb35d187b5d7b31e23f386/config/tweaks.json).
- [Raphire's Win11Debloat catalog](https://github.com/Raphire/Win11Debloat/blob/516fe42d47a57ef3f12e505b2bf260f215677ed9/Config/Apps.json), [labels](https://github.com/Raphire/Win11Debloat/blob/516fe42d47a57ef3f12e505b2bf260f215677ed9/Config/Languages/en-US/Apps.json), and [registry examples](https://github.com/Raphire/Win11Debloat/tree/516fe42d47a57ef3f12e505b2bf260f215677ed9/Regfiles).
- [farag2's Sophia Script](https://github.com/farag2/Sophia-Script-for-Windows/blob/b9010fced373be52f0ac0618edb2c55e3dd255e6/src/Sophia_Script_for_Windows_11/Module/Sophia.psm1).

Their license notices are preserved in [Notices](Notices). Modified Inter fonts use the [SIL Open Font License](Assets/Inter-OFL.txt).

## Windows references

- [Settings reference](https://learn.microsoft.com/en-us/windows/apps/develop/settings/settings-windows-11)
- [SystemParametersInfo](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow)
- [Power plans](https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/powercfg-command-line-options)
- [Windows power mode](https://learn.microsoft.com/en-us/windows/win32/api/powrprof/nf-powrprof-powersetuserconfiguredacpowermode)
- [App package removal](https://learn.microsoft.com/en-us/powershell/module/appx/remove-appxpackage)
- [Provisioned app removal](https://learn.microsoft.com/en-us/powershell/module/dism/remove-appxprovisionedpackage)
- [Optional feature servicing](https://learn.microsoft.com/en-us/powershell/module/dism/disable-windowsoptionalfeature)
- [Sign-in startup entries](https://learn.microsoft.com/en-us/windows/win32/setupapi/run-and-runonce-registry-keys)
- [Windows AI policies](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-windowsai)
- [Microsoft Edge policies](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-policies)

## License

[MIT](LICENSE).
