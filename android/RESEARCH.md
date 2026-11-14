# Android optimization research

## Graphics and gaming

| What people adjust | Vyperia v1.0.0 | What to measure |
| --- | --- | --- |
| OpenGL ES driver | Select Android default, native OpenGL ES, or ANGLE per app when Android exposes the backend. ANGLE translates OpenGL ES calls to Vulkan. A game with its own Vulkan renderer controls that renderer. [Android Vulkan guidance](https://developer.android.com/games/develop/vulkan/overview) | Check rendering correctness, frame pacing, and thermals with the same scene and settings on each backend. |
| Vendor or prerelease GPU driver | Offer preferences when the phone exposes a driver package. Prerelease drivers require a debuggable app or an explicit app opt-in. Android can apply compatibility rules on top of the preference. [AOSP driver selection](https://android.googlesource.com/platform/frameworks/base/+/HEAD/core/java/android/os/GraphicsEnvironment.java) | Compare the same game and check for regressions after GPU or phone updates. |
| Game Mode | Read the modes Android reports for the game. Standard, Performance, Battery, and Custom are available on different games and devices. [Game Mode API](https://developer.android.com/games/optimize/adpf/gamemode/gamemode-api) | A game can change fidelity, FPS, or other settings according to its selected mode. |
| Frame cap and resolution | Apply Android’s Custom Game Mode interventions where supported. A supported cap can stabilize FPS or save power. Downscaling reduces GPU work and can make the picture softer. [FPS throttling](https://developer.android.com/games/optimize/adpf/gamemode/fps-throttling) · [Game Mode interventions](https://developer.android.com/games/optimize/adpf/gamemode/gamemode-interventions) · [Android 15 shell behavior](https://android.googlesource.com/platform/frameworks/base/+/refs/heads/android15-release/services/core/java/com/android/server/app/GameManagerShellCommand.java) | Compare frame times over sustained play. Choose a cap the game and screen can consistently sustain. |
| Display refresh rate | Read the screen’s available modes and allow minimum and maximum changes on compatible versions. Lower limits can save power and higher limits can improve motion. Thermal, power, and app requirements can also affect the active rate. [AOSP refresh rates](https://source.android.com/docs/core/graphics/multiple-refresh-rate) | Compare the actual display rate and the game’s frame times separately. |
| Animations and UI effects | Adjust three animation scales and supported window blur, haptics, brightness, and input settings. Animation changes affect how long transitions last. [Android developer options](https://developer.android.com/studio/debug/dev-options) | Evaluate the responsiveness of the UI separately from workload throughput. |

On the Android 16 test device, a disposable OpenGL ES app reported native Adreno by default and ANGLE with a Vulkan 1.4 backend after switching. The test established which renderer loaded. Game performance depends on the game, driver and phone.

## Debloating and storage

| Tool or practice | What informed this release |
| --- | --- |
| [Universal Android Debloater Next Generation](https://github.com/Universal-Debloater-Alliance/universal-android-debloater-next-generation) | Package visibility, reversible disabling, and reviewing optional system packages. Its [FAQ](https://github.com/Universal-Debloater-Alliance/universal-android-debloater-next-generation/wiki/FAQ) documents how OEM protection and package dependencies affect removal. Vyperia keeps a small independently curated list and checks launchers, keyboards, core packages, active device administrators, and shared UIDs. |
| [Canta](https://github.com/samolego/Canta) | On-device Shizuku debloating. Vyperia offers messages about the specific app and restores an optional package using Android’s existing system copy when available. |
| [Hail](https://github.com/aistra0528/Hail) | Freezing apps you use infrequently and bringing them back on demand. Vyperia saves the previous enabled state of each selected app and keeps freeze actions manual. |
| [SD Maid SE](https://github.com/d4rken-org/sdmaid-se) | Storage analysis, cache maintenance, and duplicate detection. Vyperia previews shared files, hashes same-size duplicate candidates, retains one verified copy, and exposes Android’s cache-only operation when available. |
| [Android usage history](https://developer.android.com/reference/android/app/usage/UsageStatsManager) and [app archiving](https://support.google.com/android/answer/15523443) | Usage access lets Vyperia surface potentially unused apps for review. Apps with no recent opens may still provide background services. Archiving is an Android or installer workflow on supported phones. |
| [Android shared storage](https://developer.android.com/training/data-storage/manage-all-files) | Scans are scoped to Downloads, Screenshots, Movies, and DCIM. A file preview precedes deletion. On Android 11 and later, the Cleaner uses the user-granted shared storage permission. |

These projects informed the workflows. The Android code and optional package list were written for Vyperia. The app integrates Shizuku’s separately licensed API.

## Battery, background work, and network

| What people adjust | Vyperia v1.0.0 |
| --- | --- |
| Doze and App Standby | View and change eligible standby buckets, apply a per-app background restriction, or manage a user-controlled battery exemption. Android can update buckets based on use. Background and network restrictions can delay sync, jobs, and notifications. [Doze and App Standby](https://developer.android.com/training/monitoring-device-state/doze-standby) · [App Standby Buckets](https://developer.android.com/topic/performance/appstandby) |
| Battery Saver and idle apps | Set Battery Saver, its threshold, Adaptive Battery, and App Standby. Expose the cached-app freezer on builds that appear to support it. Android can freeze cached processes itself and device support varies. [AOSP cached apps freezer](https://source.android.com/docs/core/perf/cached-apps-freezer) |
| Radio scans and metered data | Adjust Bluetooth and Wi-Fi scans, keeping mobile data active, and Wi-Fi wakeup when applicable. Data Saver and per-app metered policy change background data rules. [Android Data Saver](https://developer.android.com/develop/connectivity/network-ops/data-saver) · [Network policy shell interface](https://android.googlesource.com/platform/frameworks/base/+/master/services/core/java/com/android/server/net/NetworkPolicyManagerShellCommand.java) |
| Encrypted DNS | Select a preset or custom DNS-over-TLS provider, automatic mode, or off. DNS service changes can affect lookup time and availability. Game-server latency depends on the connection and route. [Android network settings](https://support.google.com/android/answer/9654714) |
| Runtime compilation | Request ART `speed-profile` for a selected app. ART can compile hot code based on available profiles. Runtime maintenance already happens in Android and some apps have limited profile data. [Android Runtime configuration](https://source.android.com/docs/core/runtime/configure) |

## Platform boundaries

- CPU and GPU clock control, custom kernels, ZRAM overrides, and vendor-only gaming modes depend on device firmware and commonly require root or privileged vendor interfaces. Android’s [fixed performance mode](https://developer.android.com/games/optimize/adpf/fixed-performance-mode) holds a benchmark operating point below peak performance on supported phones. Vyperia uses Android’s per-game controls and shows thermal status.
- Android manages memory pressure with [LMKD](https://source.android.com/docs/core/perf/lmkd) and caches processes to reuse them. Vyperia gives you targeted freeze and force-stop controls. Repeated bulk killing would reintroduce cold app starts.
- Disabling thermal protections risks sustained throttling and instability. Android’s [thermal guidance](https://developer.android.com/games/optimize/adpf/thermal) recommends lowering workload as heat builds. The developer options for 4× MSAA and hardware overlays target specific graphics behavior and can increase the work per frame. [Developer options](https://developer.android.com/studio/debug/dev-options)
- Stats from [Perfetto FrameTimeline](https://perfetto.dev/docs/data-sources/frametimeline) can help compare stutter across repeated runs. Compare the same game scene, display mode, and approximate starting temperature. Changes to online games’ own configuration, process, files, or renderer are controlled by the game.
