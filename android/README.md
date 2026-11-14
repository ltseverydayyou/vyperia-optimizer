# Vyperia Optimizer for Android

Vyperia Optimizer is a free Android app for debloating, cleanup, and performance tuning. Install it on Android 8.0 or later. Individual controls depend on your Android version, phone, and apps.

[Download the signed APK](https://gitlab.com/ltseverydayyou/vyperia-optimizer/-/releases/permalink/latest/downloads/Vyperia-Optimizer.apk)

- **Graphics and games** offer per-app native OpenGL ES or ANGLE on Vulkan, vendor or system driver preferences, and supported Game Modes. Custom Game Mode offers an FPS cap and render scaling. Reopen your game after changing its graphics options.
- **Display** shows supported refresh rates and lets you adjust minimum and maximum limits. It also includes animation scales, screen timeout, font size, adaptive brightness, rotation, and supported input and appearance settings.
- **Battery and network** cover Battery Saver and its threshold, Adaptive Battery, cached-app freezing, Private DNS, Data Saver, and radio scanning. Per-app tools include background activity, metered data, standby buckets, and battery exemptions.
- **Apps** shows icons, game and debloat filters, batch freezing, and optional system-app removal for the current profile. The app tools also offer force stop, supported cache-only cleanup, and Android’s profile-guided compilation. Optional usage access shows app storage and adds a 30-day unused-app filter.
- **Cleaner** previews files in Downloads, Screenshots, Movies, and DCIM. Scan all files, files at least 10 MB, or exact duplicates. The duplicate scan compares file content and keeps one copy. Vyperia checks that the reviewed files are still the same before deleting them.
- **Overview and Settings** show storage, memory, battery, and thermal status where available. Choose a light or dark theme and accent, and check for new Android releases on GitLab.
- **Recovery** saves previous settings and app states. Review and restore them from the Recovery tab.

## Permissions and device support

Start [Shizuku](https://shizuku.rikka.app/) and choose **Connect Shizuku** in Vyperia to apply system tweaks or manage apps. These tools work without root. Settings you change can persist across restarts. Shizuku may need to be started again after restarting the phone.

ANGLE runs compatible OpenGL ES apps through Vulkan. A game that already uses Vulkan selects and controls its own renderer. Android and the phone vendor determine driver availability, supported display modes, and Game Mode behavior. A frame rate limit can reduce peak FPS or improve consistency depending on the game.

Freezing keeps the app’s data and records its enabled state. Core packages, launchers, keyboards, active device admins, shared-UID apps, and most system apps are protected. Optional system-app removal uses the current Android profile. Its Recovery action registers the underlying system package, and restored data and updates depend on Android.

File scans require shared storage access. File deletion and user-app uninstallation may permanently remove data. Usage access is optional, and the unused-app filter reflects the history Android provides. Vyperia does not upload app usage, package lists, or file contents.

[Android optimization research and references](RESEARCH.md)

## Build on Termux

Install Java, AAPT2, AIDL, apksigner, Python, curl, and unzip. From the Android source directory run:

    bash tools/build-termux.sh

The build produces `app/build/outputs/apk/release/Vyperia-Optimizer.apk`. It uses API 36 to compile and can install on API 26 or later. The first release build generates a signing key in Termux’s private storage at `~/.local/share/vyperia-optimizer/signing`. Keep a private backup of the key and passphrase for later app updates. Increase `versionCode` and update `versionName` in `app/build.gradle` for the next version.

You can also open this directory as an Android Studio project. The APK includes the MIT license notice for Shizuku API 13.1.5.
