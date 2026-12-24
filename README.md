# Vyperia Optimizer

Free, open-source optimizer apps for Windows and Android. Both are available without accounts, ads, or subscriptions.

[Windows EXE](https://github.com/ltseverydayyou/vyperia-optimizer/releases/download/v1.2.0-windows/Vyperia-Optimizer.exe) · [Android APK](https://github.com/ltseverydayyou/vyperia-optimizer/releases/download/v1.2.0-android/Vyperia-Optimizer.apk) · [All releases](https://github.com/ltseverydayyou/vyperia-optimizer/releases)

## Android

The Android app supports Android 8.0 and later. It offers optional Shizuku access for per-app graphics drivers, ANGLE on Vulkan, Game Mode, display refresh-rate limits, app freezing, and battery and network controls. It also shows app icons and storage use and previews large and duplicate files for cleanup. Recovery saves the previous app states and settings.

[Android features and build instructions](android/README.md) · [Android optimization research](android/RESEARCH.md)

## Windows features

- **Windows tweaks and six presets** for gaming, privacy, browsers, and File Explorer. Includes the classic Windows 11 right-click menu, Explorer thumbnails and tooltips, and shortcut naming. Search the catalog and restore original values from Recovery.
- **187 debloat entries** covering optional Windows apps, promoted software, and manufacturer utilities. The current-user and installed-package views show local app icons. Review selected catalog apps before uninstalling. Keep selections persist across restarts and exclude apps from bulk selection. The Desktop programs tab lists registered Win32/MSI programs, with a guided uninstall and leftover-cleanup workflow, supported silent uninstall, and separate Keep controls. Use Reinstall to register a remaining package or open Microsoft Store.
- **Windows provisioning** controls for packages Windows preinstalls when new accounts are created.
- **26 optional feature entries** using Windows servicing to disable or restore components where available.
- **Power plans** for Balanced, Power Saver, High Performance, and Ultimate Performance where Windows exposes their templates. Edit screen and sleep timers, AC and battery power modes, and per-app GPU preferences.
- **App resolution** for internal render scaling in compatible Unreal games and exact window sizing. Save per-executable profiles, generate Unity and Unreal launch options, and change or restore a running app’s CPU priority.
- **Purple by default**, with dark and light appearance, preset or custom accents, and an optional compact sidebar.
- **Tray icon** with a styled right-click menu for window controls, power plans, debloating, presets, updates, and Exit.
- **Taskbar shortcuts** for opening Vyperia, reviewing the gaming preset, managing power, debloating, and checking for updates.
- **Optional sign-in actions** to open in the tray and apply a selected plan or eligible preset once when you sign in.
- **Update checker** for new versions and refreshed builds published to this project. Open the release page to review and download updates.
- **Startup manager** with app icons, search, source and status filters, current and all-user Run keys, startup folders, Task Manager approval states, state backup and import, and Recovery for removed entries.
- **App downloader** with 110 WinGet packages, installer download or installation, architecture selection, and a destination folder.
- **Cleaner** with a file-by-file preview of temporary files, crash reports, selected browser caches and profile data, shader caches from NVIDIA, AMD and Intel, thumbnail databases, and Recycle Bin contents.
- **Network and Hosts** with custom or preset IPv4 and IPv6 DNS per adapter, a ping test, DNS-cache clearing, and a hosts-file editor with backup.
- **Diagnostics** for file locks, physical disk and process I/O, and hardware reports you can copy or save.
- **Registry repair and integration** for common local restrictions, Windows Firewall, environment variables, and a desktop context menu shortcut.

## Run

Download `Vyperia-Optimizer.exe` and open it on Windows 10 22H2 or Windows 11 with .NET Framework 4.8 or newer.

Vyperia reads your current Windows settings. Select the changes you want and review them before applying. Features labeled **All users** require administrator access. The app can reopen itself as administrator for these operations.

Preferences and original setting backups are stored in `%LOCALAPPDATA%\Vyperia\Optimizer`. Windows usually retains tweaks after a restart. Enable **Run Vyperia at sign-in** in Settings only if you want the app to launch or apply your selected sign-in actions.

### Tweak recommendations

Cards show their purpose (such as Performance, Debloat, Privacy or Desktop), the current and target settings, and a recommendation level. **Recommended** is a curated list of generally low-risk preferences; **Optional** reflects personal customization; **Situational** indicates specific use cases with compatibility or functionality tradeoffs; **Not recommended** flags settings that can weaken important protection, recovery or functionality. None guarantee additional FPS. Filter by recommendation, search by purpose or name, and choose specific changes. The "Select recommended" button stages only matching, available, low-risk, non-deliberate changes; it never applies them without review. Actual setting values, explanations, scope and recovery remain visible.

The startup animation uses the existing theme and real initialization stages. It follows Windows animation preferences by default; Settings can explicitly animate the startup screen or disable it. High contrast stays static. It never creates a separate startup window. Tray-only sign-in launches remain silent when configured.

### Power

Use the Power page to select an installed plan. If a standard plan is missing, choose a template and use **Add plan**. Windows may expose only Balanced on Modern Standby devices. The AC and battery power-mode controls are available when Windows supports them.

Performance plans may increase heat and battery use. Timer values use minutes, with **0** meaning **Never**. Recovery saves original plan choices, timers, and power modes.

### Performance Lab (Windows 1.2.0)

The Performance Lab samples CPU, RAM, Windows GPU engine counters and running desktop applications on demand. No persistent monitor or RAM-cleaning loop is installed. GPU load represents the busiest reported engine, not total GPU utilization; dedicated allocation is aggregated across reported adapters. Hardware without compatible counters shows unavailable.

Native power settings are discovered from Windows for the active plan and selected AC/DC source. Processor energy preference, frequency-state bounds, boost, core parking, hybrid processor settings, PCIe link policy and wireless power policy use the Windows power APIs. Hybrid controls require heterogeneous CPU cores. Numeric ranges and enumerated indices are validated; unsupported settings are omitted. Gaming, Balanced and Efficiency are reviewable suggestions, never automatically applied. Select individual policies, confirm their current and requested values, then apply. The original-value recovery journal records each change and verifies it by reading the value back. Completed changes are rolled back when a batch fails if the values have not been independently modified. Firmware and drivers ultimately determine whether a policy affects performance or power consumption.

Select a running desktop app to request Above Normal or Below Normal CPU priority. System executables, other sessions, and realtime/high priority are excluded. The process identity and current priority are rechecked before modifying it. Changes are temporary for the process; restore from the app or allow it to exit. Normal exit attempts to restore priorities changed during the Optimizer session. Windows graphics preference uses the existing Recovery-backed per-executable feature; it cannot force an arbitrary game to switch rendering APIs.

The CPU/memory benchmark reports medians of three trials and supports a persistent user-selected baseline. The optional storage test writes and flushes a temporary 32 MiB file and deletes it immediately. Measurements vary with other workloads, thermal state, and power source; they are not game FPS results.

On a Windows machine, build first, then run `tests/Test-WindowsPerformance.ps1`. Its power write tests use an inactive duplicate plan that is removed afterward. No active-plan changes are made. It also checks a disposable process and actual benchmarks.

References: [Microsoft processor power management](https://learn.microsoft.com/windows-hardware/customize/power-settings/configure-processor-power-management-options), [power management API](https://learn.microsoft.com/windows/win32/power/power-management-functions), [processor efficiency class](https://learn.microsoft.com/windows/win32/api/winnt/ns-winnt-processor_relationship).

### App resolution

Open **Resolution** and select a running window or browse to a game’s executable. In **Internal render resolution**, choose **Unreal Engine** and enter a render scale. For example, 50% requests about 960 × 540 for the 3D scene inside a 1920 × 1080 window. Use **Copy launch arguments** for a game launcher or **Copy console commands** for a game with an enabled console. Compatible games can also use an FPS cap and nearest-neighbor upscaling for a blockier image. Games can override the settings or clamp the requested scale.

Roblox for Windows controls its own render resolution and exposes graphics quality levels. Unity games expose render scaling through each game's own graphics menu when the developer implements it.

Choose **Window size** when you want to change the dimensions of a running window or generate window size arguments for Unity or Unreal. **Restore window** returns a resized window to its earlier placement during the session.

Find **Use the classic right-click menu** in Tweaks on Windows 11. Sign out and back in after applying or restoring it. Explorer behavior can vary with Windows updates.

### App downloads and cleanup

The downloader uses Microsoft App Installer's Windows Package Manager. Availability and supported architectures depend on the package publisher. Enable WinGet through the Microsoft Store App Installer link inside the app.

The Cleaner previews what will be deleted. Browser sessions, passwords, cookies, and the Recycle Bin require an explicit selection. Use Firefox's own history controls to preserve bookmarks.

### Expanded Windows optimization

The Windows 1.1.0 catalog includes app-permission policies, browser privacy and feature controls (including Brave), optional service startup changes, advanced graphics troubleshooting, device companion app control, and optional Windows feature management with search and status filtering. Changes use the original-value recovery journal where supported. No hardware-dependent performance gain is guaranteed. App removal and optional feature changes may require independent recovery or reinstall.

Additional reference material: [WinUtil tweak catalog](https://github.com/ChrisTitusTech/winutil/blob/main/config/tweaks.json), [Hone optimization categories](https://support.hone.gg/hc/en-gb/articles/4758238924959-Recommended-Optimizations-to-Use), [Microsoft app privacy policies](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-privacy), [Microsoft Windows AI policies](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-windowsai), and [Win11Debloat app catalog](https://github.com/Raphire/Win11Debloat/blob/master/Config/Apps.json).

### Debloat and recovery

Catalog matching supports explicitly listed legacy package-name suffixes, with a second Windows inventory check before removal. Desktop uninstall uses the registered vendor/MSI engine and waits for its exit. The uninstaller verifies the program is no longer registered before enabling leftover cleanup. Exact product-name folders and registry keys are previewed and require explicit selection; files are quarantined, registry keys exported, and backups can be reviewed or permanently deleted. Verified stale non-MSI registrations can be backed up and removed. Cleanup is conservative: shared folders, ambiguous product matches, links, cross-drive folder moves, and inaccessible items may be skipped. No bulk desktop uninstall is performed. Force Uninstall is a last-resort option for a verified exclusive desktop install. It bypasses the vendor, quarantines the installation folder, exports its exact registry entry, backs up owned startup targets and then scans for reviewed leftovers. Shared, MSI, protected, running, service-bound or ambiguous installations are blocked. Backups are recoverable and do not release disk space until you explicitly purge them.

Removing an app may remove its local data. Reinstall availability depends on Windows and Microsoft Store. Removing provisioning affects future accounts and requires the original packages and any dependencies or licenses to reverse.

Disabling optional Windows features can affect dependent apps and may require a restart. Explorer, Start, browser, and policy changes may need a sign-out or restart. Device capabilities, drivers, Windows editions, and domain or MDM policies affect availability. Advanced tweaks can affect Windows Update, Explorer SmartScreen, system recovery, networking, and other Windows functions. Reboot where indicated.

## Build

Install the .NET SDK and the .NET Framework 4.8 developer pack on Windows.

```powershell
.\build.ps1
```

The portable executable and checksum are created under `dist\<version>\`.

For a future release, update `<Version>` in `Vyperia.Optimizer.csproj`, build, and publish the executable with a matching version tag such as `v1.0.1`. The Windows updater compares the version in the Windows package asset URL, not the shared GitHub release tag. It reads the Windows package checksum to recognize a replacement build of the same Windows version. Android independently compares APK package versions. Shared releases may contain different Windows and Android versions.

## Open-source references

The settings engine and desktop interface are maintained in this project. Catalog candidates and Windows preference examples were adapted from these MIT-licensed projects.

- [Chris Titus Tech WinUtil](https://github.com/ChrisTitusTech/winutil/blob/74607a0613d817eeb5cb35d187b5d7b31e23f386/config/tweaks.json).
- [Raphire's Win11Debloat catalog](https://github.com/Raphire/Win11Debloat/blob/516fe42d47a57ef3f12e505b2bf260f215677ed9/Config/Apps.json), [labels](https://github.com/Raphire/Win11Debloat/blob/516fe42d47a57ef3f12e505b2bf260f215677ed9/Config/Languages/en-US/Apps.json), and [registry examples](https://github.com/Raphire/Win11Debloat/tree/516fe42d47a57ef3f12e505b2bf260f215677ed9/Regfiles).
- [farag2's Sophia Script](https://github.com/farag2/Sophia-Script-for-Windows/blob/b9010fced373be52f0ac0618edb2c55e3dd255e6/src/Sophia_Script_for_Windows_11/Module/Sophia.psm1).

The feature list and workflows in [hellzerg Optimizer](https://github.com/hellzerg/optimizer) informed the Windows tools. Vyperia implements them independently.

The MIT license notices are preserved in [Notices](Notices). Modified Inter fonts use the [SIL Open Font License](Assets/Inter-OFL.txt).

## Windows references

- [Settings reference](https://learn.microsoft.com/en-us/windows/apps/develop/settings/settings-windows-11)
- [SystemParametersInfo](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow)
- [Windows client size and DirectX back buffers](https://learn.microsoft.com/en-us/windows/win32/direct3darticles/dxgi-best-practices)
- [Unity player launch options](https://docs.unity.com/en-us/engine/6000.0/manual/unity-editor/command-line-arguments/player)
- [Unreal launch options](https://dev.epicgames.com/documentation/unreal-engine/command-line-arguments-in-unreal-engine)
- [Unreal screen percentage](https://dev.epicgames.com/documentation/unreal-engine/scalability-reference-for-unreal-engine#resolutionscale)
- [Roblox graphics quality](https://en.help.roblox.com/hc/en-us/articles/203314310-Graphics-Quality)
- [Roblox Fast Flag allowlist](https://devforum.roblox.com/t/allowlist-for-local-client-configuration-via-fast-flags/3966569)
- [Classic right-click menu registry settings](https://pureinfotech.com/bring-back-classic-context-menu-windows-11/)
- [Power plans](https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/powercfg-command-line-options)
- [Windows power mode](https://learn.microsoft.com/en-us/windows/win32/api/powrprof/nf-powrprof-powersetuserconfiguredacpowermode)
- [App package removal](https://learn.microsoft.com/en-us/powershell/module/appx/remove-appxpackage)
- [Provisioned app removal](https://learn.microsoft.com/en-us/powershell/module/dism/remove-appxprovisionedpackage)
- [Optional feature servicing](https://learn.microsoft.com/en-us/powershell/module/dism/disable-windowsoptionalfeature)
- [Sign-in startup entries](https://learn.microsoft.com/en-us/windows/win32/setupapi/run-and-runonce-registry-keys)
- [Windows AI policies](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-windowsai)
- [Microsoft Edge policies](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-policies)
- [WinGet downloads](https://learn.microsoft.com/en-us/windows/package-manager/winget/download)
- [Netsh network and DNS commands](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/netsh-interface)
- [Windows Restart Manager](https://learn.microsoft.com/en-us/windows/win32/rstmgr/functions)
- [Windows Update policies](https://learn.microsoft.com/en-us/windows/deployment/update/waas-wu-settings)

## License

[MIT](LICENSE).
