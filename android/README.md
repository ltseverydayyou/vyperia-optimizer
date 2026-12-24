# Vyperia Optimizer for Android

Vyperia Optimizer is a free Android app for debloating, cleanup, and performance tuning. Install it on Android 8.0 or later. Individual controls depend on your Android version, phone, and apps.

[Download the signed APK](https://github.com/ltseverydayyou/vyperia-optimizer/releases/download/v1.2.0-android/Vyperia-Optimizer.apk)

- **Graphics and games** offer per-app native OpenGL ES or ANGLE on Vulkan, vendor or system driver preferences, and supported Game Modes. Choose **Tweaks → Graphics → your game → Game resolution and FPS** to enter a percentage, a target size in pixels, or an FPS cap. Review the fullscreen estimate and optionally activate Custom Game Mode when applying it. Use **Restart game** to reopen a supported game.
- **Display** shows supported refresh rates and lets you adjust minimum and maximum limits. It also includes custom animation multipliers and screen timeouts, font size, adaptive brightness, rotation, and supported input and appearance settings.
- **Battery and network** cover Battery Saver and its custom threshold, Adaptive Battery, cached-app freezing, Private DNS, Data Saver, and radio scanning. Per-app tools include background activity, metered data, standby buckets, and battery exemptions.
- **Apps** shows icons, game and debloat filters, batch freezing, and optional system-app removal for the current profile. The app tools also offer force stop, supported cache-only cleanup, and Android’s profile-guided compilation. Optional usage access shows app storage and adds a 30-day unused-app filter.
- **Cleaner** previews files in Downloads, Screenshots, Movies, and DCIM. Scan all files, files at least 10 MB, or exact duplicates. The duplicate scan compares file content and keeps one copy. Vyperia checks that the reviewed files are still the same before deleting them.
- **Overview and Settings** show storage, memory, battery, and thermal status where available. Choose Black, Blurple, Midnight Purple, Ocean, Forest, Rose, Light, or your own background and accent colors. Check for new Android releases on GitHub.
- **Root controls** show the CPU governor and maximum clock for each supported CPU policy, the Adreno clock cap and live statistics on supported KGSL devices, ZRAM usage, swap settings, and the I/O scheduler and read-ahead for user data storage.
- **Recovery** saves previous settings and app states. Review and restore them from the Recovery tab. Root controls have their own Restore buttons.

## Root controls

Open **Tweaks → Root → Check root access** after granting Vyperia access in KernelSU or your device’s root manager. The app reads what the running kernel provides. Available CPU and GPU clock steps come from the driver. The GPU control lowers the existing ceiling, and the kernel still manages thermal limits.

Each successful change is read back from the kernel. Use **Restore** next to the control to recover the saved original. Kernel values are current-boot settings. After a successful root check, opening the Root tab again automatically reads the current session while root access is available. Use **Forget auto-check** to stop this behavior.

When Shizuku cache cleanup is unavailable, **Apps → app → Clear app cache with root** uses Android’s cache-only command on builds that provide it. Android manages the cache files for the selected profile.

[CPU frequency policies](https://docs.kernel.org/admin-guide/pm/cpufreq.html) · [Swap settings](https://docs.kernel.org/admin-guide/sysctl/vm.html) · [Block I/O settings](https://docs.kernel.org/block/queue-sysfs.html)

## Android 1.0.3 expanded tuning

For games without a game category, choose **Tweaks - Graphics - Show all apps**, select the package, and use **App render resolution**. Android compatibility overrides offer 30-90% scaling and 100% default. Pin an app to the games list without changing its manifest. Reopen the app after applying. This is separate from Game Mode, which Android can refuse for unregistered games. The FPS cap is not fabricated for unsupported packages.

The graphics menu also includes a presented-frame sample using SurfaceFlinger, with median and 95th-percentile frame intervals, speed compilation, and app background/battery settings. The sample is not an always-on FPS overlay. When the compositor does not expose recent timestamps, UI renderer statistics are explicitly distinguished from gameplay FPS.

**Tweaks - Display** adds global logical resolution presets. **Tweaks - Root** discovers writable CPU policy, GPU, memory, I/O, TCP and cooling controls; RedMagic NX809J also exposes supported fan levels, touch driver modes and manual charging permission. Values are checked against available controls and read back after applying. Recovery retains previous settings. Root settings are session-specific; vendor services may override them. Rootless Shizuku users can use the Android-level controls where their OS allows them.

No thermal protection is disabled. Unsupported charging thresholds on NX809J are read-only; manual charging pause is not bypass charging. ZRAM resize and compression changes are not performed on an active swap device.

Run the local regression checks with `bash tools/test-optimizer.sh`. These exercise resolution presets, frame timestamp parsing and kernel capability validation without changing any system setting.

## Android 1.2.0 performance lab

The new Vyperia interface uses native transitions, responsive control tiles, status indicators and an optional reduced-motion setting. Existing themes are preserved.

- Root: dynamically discover supported CPU clock and boost choices, GPU limits, kernel memory/writeback, I/O and network controls, including appropriate verified NX819J touch/charging interfaces. Unknown or read-only controls are not presented as writable. Changes are session-bound, backed up and read back, with ordinary thermal limits retained.
- Kernel pressure: inspect CPU, memory and I/O stall percentages, available memory, swap and pending writes rather than treating low free RAM as a problem.
- Shizuku: compile profiles for up to five individually selected eligible user apps with ART, inspect compiler filter/reason and per-app PSS/RSS/swap, and ask Android to kill only safely reclaimable cached processes. The measured PSS difference is not guaranteed permanently freed RAM.
- Power and Network report actual thermal pressure, available RAM, Wi-Fi signal, TX/RX rates and retry share. Link rate is not internet speed.
- General > Performance lab runs three bounded local SHA-256, memory copy and synced storage write microbenchmarks, optionally compares with a saved baseline, and aborts when thermal pressure is severe. Tests have no root requirement and do not estimate game FPS.

The refined 1.2.0 interface uses a custom animated battery circuit illustration tied to the actual charge broadcast, varied panel geometry, stronger navigation icons and native themed dialogs. It stops decorative charging motion when unplugged or hidden.

- Expanded root discovery exposes advertised GPU wake clocks, UFS frequencies and governors, supported Android task-group utilization clamps and scheduler hints, and additional I/O/TCP controls. On the RedMagic NX819J test device the read-only capability scan found 51 writable controls; other phones may have fewer or different controls.
- Graphics > GPU capabilities reports device drivers. Per-app tools report observed GLES/Vulkan/ANGLE usage, Android UI pipeline and GPU memory where supported. Driver preferences select native OpenGL ES or ANGLE (OpenGL ES translated to Vulkan) when available. They cannot turn an arbitrary native Vulkan application into OpenGL ES, and do not guarantee FPS improvements.
- Per-app workload profiles review individual supported changes and save/verify them before applying, including game mode, app render resolution and background policy; restore selected backed-up values from the app tools.
- GPU Render Lab measures the actual optimizer's OpenGL ES renderer via a fixed 720p offscreen shader, waiting for GPU completion and reporting median/P95 times. It is not game FPS and does not change drivers. The first successful sample is a baseline.

App selection, Graphics results, per-app tools and batch confirmation lists use actual installed launcher icons, including enabled icon aliases when supported. Search pickers by app name or package identifier. Icons are loaded off the UI thread through a bounded cache.

### Reviewable presets and Shizuku release sources

General, Graphics, Battery, Network, Display, Root, Developer and Android sections now offer purpose-specific presets. Review individual supported controls, opt into each change, and confirm the exact values. Root profiles use the current boot's advertised kernel values and roll back in reverse order when a write or verification fails; Android and per-app changes are backed up in Recovery. No preset disables thermal protection or claims guaranteed FPS gains.

The Shizuku card defaults to the independent [thedjchi fork](https://github.com/thedjchi/Shizuku/releases/latest), which adds Android 17 support, and retains [original RikkaApps Shizuku](https://github.com/RikkaApps/Shizuku/releases/latest) as an option. Download progress reports transferred bytes and total when known; otherwise it is indeterminate. Downloads can be cancelled or retried and are tracked across screen changes. The optimizer checks the APK package and expected release signing certificate and size, plus GitHub's SHA-256 digest when supplied. The two providers share a package name but differ in signing keys; Android cannot update one over the other. The app warns and never automatically uninstalls an existing Shizuku or bypasses Android installation consent.

Run all local regressions:

    bash tools/test-optimizer.sh
    bash tools/test-root-kernel.sh
    bash tools/test-performance.sh

## Permissions and device support

Start [Shizuku](https://shizuku.rikka.app/), then authorize Vyperia once to apply advanced tweaks or manage apps. Vyperia reconnects whenever the authorized service is running. Use **Settings → Shizuku** to pause auto-connect or choose and download the latest recommended fork or official APK. If the Shizuku service stops, start it again using your usual method.

Without Shizuku, grant **Modify system settings** to change screen timeout, text size, rotation, adaptive brightness and input feedback. **Tweaks → Android** also links to Android’s own settings. **Tweaks → Developer** offers charging behavior, touch overlays, supported multi-window controls and a shortcut to Android’s Developer options. Recovery tracks direct settings changes from both access methods.

**Tweaks → General → Profiles** lets you review and apply faster transitions, lower idle radio use, or quiet touch controls in one step.

ANGLE runs compatible OpenGL ES apps through Vulkan. A game that already uses Vulkan selects and controls its own renderer. Android and the phone vendor determine driver availability, supported display modes, and Game Mode behavior. A frame rate limit can reduce peak FPS or improve consistency depending on the game.

The resolution field accepts a decimal percentage, including values below 30%, down to a size that rounds to at least one pixel in both dimensions. Pixel sizes are aspect-ratio-preserving bounds for the fullscreen estimate. The editor also accepts up to 200% on builds that support increasing resolution. Android or the game can limit the displayed effect. Recovery saves the previous custom settings and any mode switch made by the editor.

Freezing keeps the app’s data and records its enabled state. Core packages, launchers, keyboards, active device admins, shared-UID apps, and most system apps are protected. Optional system-app removal uses the current Android profile. Its Recovery action registers the underlying system package, and restored data and updates depend on Android.

File scans require shared storage access. File deletion and user-app uninstallation may permanently remove data. Usage access is optional, and the unused-app filter reflects the history Android provides. Vyperia does not upload app usage, package lists, or file contents.

[Android optimization research and references](RESEARCH.md)

## Build on Termux

Install Java, AAPT2, AIDL, apksigner, Python, curl, and unzip. From the Android source directory run:

    bash tools/build-termux.sh

The build produces `app/build/outputs/apk/release/Vyperia-Optimizer.apk`. It uses API 36 to compile and can install on API 26 or later. The first release build generates a signing key in Termux’s private storage at `~/.local/share/vyperia-optimizer/signing`. Keep a private backup of the key and passphrase for later app updates. Increase `versionCode` and update `versionName` in `app/build.gradle` for the next version.

You can also open this directory as an Android Studio project. The APK includes the MIT license notice for Shizuku API 13.1.5.
