package com.vyperia.optimizer;

import android.os.Build;
import android.provider.Settings;
import android.widget.LinearLayout;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

final class SystemTools {
    private final MainActivity ui;

    SystemTools(MainActivity ui) { this.ui = ui; }

    void developer() {
        LinearLayout presets = ui.card(ui.body);
        ui.cardText(presets, "Developer presets", "Review diagnostic switches separately from performance controls.");
        ui.gap(presets, 9);
        ui.control(presets, "Clean screen diagnostics", "Remove extra touch and pointer overlays, and stop verbose Wi-Fi logs if supported.", "Shizuku",
                () -> diagnosticsPreset(false));
        ui.gap(presets, 7);
        ui.control(presets, "Input troubleshooting", "Show touch markers and pointer movement temporarily; this is a diagnostic preset, not a boost.", "Shizuku",
                () -> diagnosticsPreset(true));
        LinearLayout settings = ui.card(ui.body);
        ui.cardText(settings, "Developer options", "Open Android’s Developer options for wireless debugging, pairing and other device-specific controls.");
        ui.gap(settings, 10);
        ui.buttons(settings, "Open Developer options", () -> ui.settings(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS),
                "Shizuku setup", () -> ui.url(ShizukuAccess.GUIDE));
        if (!ui.connected()) ui.linkShizuku(settings);

        LinearLayout screen = ui.card(ui.body);
        ui.cardText(screen, "Screen and input", null);
        ui.gap(screen, 10);
        String awake = DeviceOptions.STAY_AWAKE;
        ui.control(screen, "Stay awake while charging", "Keep the display on for the selected power sources.",
                current(awake), this::stayAwake);
        for (int i = 0; i < 2; i++) addToggle(screen, DeviceOptions.DEVELOPER[i]);

        LinearLayout windows = ui.card(ui.body);
        ui.cardText(windows, "Multi-window", "Support varies by firmware and launcher.");
        for (int i = 2; i < DeviceOptions.DEVELOPER.length; i++) addToggle(windows, DeviceOptions.DEVELOPER[i]);

        if (ui.connected() && ui.device.optBoolean("wifiLog")) {
            LinearLayout wifi = ui.card(ui.body);
            ui.cardText(wifi, "Wi-Fi diagnostics", null);
            ui.gap(wifi, 10);
            ui.control(wifi, "Wi-Fi verbose logging", "Record more Wi-Fi details for troubleshooting.", null,
                    () -> pick(DeviceOptions.WIFI_LOG, "Wi-Fi verbose logging",
                            "Use verbose logging while investigating a connection issue.",
                            new String[]{"On", "Off"}, new String[]{"1", "0"}));
        }
    }

    void android() {
        LinearLayout presets = ui.card(ui.body);
        ui.cardText(presets, "Device presets", "Choose practical screen and touch preferences. These do not increase CPU or GPU speed.");
        ui.gap(presets, 9);
        ui.control(presets, "Power-friendly screen", "Adaptive brightness, a shorter idle screen timeout and optional quiet haptics.", null,
                () -> reviewPreset("Power-friendly screen", "Adaptive brightness varies with surroundings; shorter screen timeouts may interrupt reading.",
                        new String[]{"screen_brightness_mode", "screen_off_timeout", "haptic_feedback_enabled"},
                        new String[]{"Adaptive brightness", "Screen timeout (30 seconds)", "Touch vibration"}, new String[]{"1", "30000", "0"}));
        ui.gap(presets, 7);
        ui.control(presets, "Quiet touch controls", "Choose which interaction sounds or vibration to turn off.", null, this::quiet);
        LinearLayout access = ui.card(ui.body);
        ui.cardText(access, "Android settings access", ui.connected() ? "Shizuku is connected."
                : Settings.System.canWrite(ui) ? "Android allows Vyperia to edit basic system settings." :
                "Basic controls use Android’s Modify system settings permission.");
        if (!ui.connected() && !Settings.System.canWrite(ui)) {
            ui.gap(access, 9);
            ui.push(access, ui.button("Allow system settings changes", true, ui::writePermission));
        }

        LinearLayout display = ui.card(ui.body);
        ui.cardText(display, "Display and input", null);
        for (DeviceOptions.Toggle option : DeviceOptions.DISPLAY)
            if (DeviceOptions.canWriteLocally(option.id)) addToggle(display, option);
        ui.gap(display, 7);
        ui.control(display, "Locked screen rotation", "Choose an orientation and turn off auto-rotate.",
                "1".equals(ui.state.read("accelerometer_rotation")) ? "Auto" : current(DeviceOptions.ROTATION), this::rotation);
        shortcut(display, "Display settings", null, Settings.ACTION_DISPLAY_SETTINGS);
        if (Build.VERSION.SDK_INT >= 28) shortcut(display, "Night Light", null, "android.settings.NIGHT_DISPLAY_SETTINGS");
        if (Build.VERSION.SDK_INT >= 31) shortcut(display, "Extra dim", null, "android.settings.REDUCE_BRIGHT_COLORS_SETTINGS");
        shortcut(display, "Sound and volume", null, Settings.ACTION_SOUND_SETTINGS);
        shortcut(display, "Accessibility", null, Settings.ACTION_ACCESSIBILITY_SETTINGS);

        LinearLayout notifications = ui.card(ui.body);
        ui.cardText(notifications, "Apps and notifications", null);
        for (DeviceOptions.Toggle option : DeviceOptions.NOTIFICATIONS) addToggle(notifications, option);
        if (Build.VERSION.SDK_INT >= 30) shortcut(notifications, "Notification history", null, "android.settings.NOTIFICATION_HISTORY");
        shortcut(notifications, "Notification settings", null, "android.settings.NOTIFICATION_SETTINGS");
        shortcut(notifications, "Default apps", null, Settings.ACTION_MANAGE_DEFAULT_APPS_SETTINGS);
        shortcut(notifications, "Background battery access", null, Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS);
        shortcut(notifications, "Storage settings", null, Settings.ACTION_INTERNAL_STORAGE_SETTINGS);

        LinearLayout connections = ui.card(ui.body);
        ui.cardText(connections, "Connections", null);
        shortcut(connections, "Wi-Fi", null, Settings.ACTION_WIFI_SETTINGS);
        shortcut(connections, "Bluetooth", null, Settings.ACTION_BLUETOOTH_SETTINGS);
        shortcut(connections, "Data usage", null, Settings.ACTION_DATA_USAGE_SETTINGS);
        if (Build.VERSION.SDK_INT >= 28) shortcut(connections, "Private DNS", null, "android.settings.PRIVATE_DNS_SETTINGS");
    }

    void profiles() {
        LinearLayout card = ui.card(ui.body);
        ui.cardText(card, "General presets", "Select only the changes you want. Review exact previous values and restore them in Recovery.");
        ui.gap(card, 10);
        ui.control(card, "Faster transitions", "Set animation scales to 0.5× and disable window blur where supported.",
                "Shizuku", this::fast);
        ui.gap(card, 7);
        ui.control(card, "Standard Android motion", "Restore 1x transition duration and supported window blur preferences.", "Shizuku", this::normalMotion);
        ui.gap(card, 7);
        ui.control(card, "Lower idle radio use", "Turn off background location scanning and cellular standby on Wi-Fi.",
                "Shizuku", this::idle);
        ui.gap(card, 7);
        ui.control(card, "Quiet touch controls", "Turn off touch sounds, touch vibration, and dial pad tones.",
                null, this::quiet);
    }

    private void fast() {
        List<String> keys = new ArrayList<>(Arrays.asList(AndroidTools.ANIMATIONS));
        List<String> labels = new ArrayList<>(Arrays.asList(AndroidTools.ANIMATION_NAMES));
        List<String> values = new ArrayList<>(Arrays.asList("0.5", "0.5", "0.5"));
        if (ui.device.optBoolean("blur")) {
            keys.add("disable_window_blurs");
            labels.add("Disable window blur");
            values.add("1");
        }
        reviewPreset("Faster transitions", "Shortens transitions, not CPU/GPU workload throughput.", keys.toArray(new String[0]), labels.toArray(new String[0]), values.toArray(new String[0]));
    }

    private void idle() {
        reviewPreset("Lower idle radio use", "Location fixes and Wi-Fi-to-cellular handoff may take longer.",
                new String[]{"mobile_data_always_on", "wifi_scan_always_enabled", "ble_scan_always_enabled"},
                new String[]{"Keep mobile data active", "Wi-Fi scanning", "Bluetooth scanning"},
                new String[]{"0", "0", "0"});
    }

    private void quiet() {
        reviewPreset("Quiet touch controls", "Convenience settings, not a performance benchmark.",
                new String[]{"sound_effects_enabled", "haptic_feedback_enabled", "dtmf_tone"},
                new String[]{"Touch sounds", "Touch vibration", "Dial pad tones"},
                new String[]{"0", "0", "0"});
    }

    private void normalMotion() {
        List<String> keys = new ArrayList<>(Arrays.asList(AndroidTools.ANIMATIONS));
        List<String> labels = new ArrayList<>(Arrays.asList(AndroidTools.ANIMATION_NAMES));
        List<String> values = new ArrayList<>(Arrays.asList("1", "1", "1"));
        if (ui.device.optBoolean("blur")) {
            keys.add("disable_window_blurs"); labels.add("Disable window blur"); values.add("0");
        }
        reviewPreset("Standard Android motion", "Restores the selected visual preferences. Recovery retains original values.",
                keys.toArray(new String[0]), labels.toArray(new String[0]), values.toArray(new String[0]));
    }

    private void diagnosticsPreset(boolean troubleshooting) {
        List<String> keys = new ArrayList<>(Arrays.asList("show_touches", "pointer_location"));
        List<String> labels = new ArrayList<>(Arrays.asList("Show taps", "Pointer location"));
        List<String> values = new ArrayList<>(Arrays.asList(troubleshooting ? "1" : "0", troubleshooting ? "1" : "0"));
        if (!troubleshooting && ui.device.optBoolean("wifiLog")) {
            keys.add(DeviceOptions.WIFI_LOG); labels.add("Wi-Fi verbose logging"); values.add("0");
        }
        reviewPreset(troubleshooting ? "Input troubleshooting" : "Clean screen diagnostics",
                troubleshooting ? "Diagnostic overlays are visible and may add overhead. Restore them after testing." :
                "Removes optional overlays and extra logging; it does not change thermal, debugging access or network settings.",
                keys.toArray(new String[0]), labels.toArray(new String[0]), values.toArray(new String[0]));
    }

    private void reviewPreset(String name, String detail, String[] keys, String[] labels, String[] values) {
        IOptimizerShell shell = ui.connected() ? ui.shell : null;
        ui.task("Reading supported preset controls...", () -> {
            List<PresetOption> options = new ArrayList<>();
            for (int i = 0; i < keys.length; i++) {
                if (shell == null && !DeviceOptions.canWriteLocally(keys[i])) continue;
                try {
                    String before = ui.state.read(shell, keys[i]);
                    if (!OptimizerState.equiv(before, values[i]))
                        options.add(new PresetOption(keys[i], labels[i], before, values[i]));
                } catch (Exception ignored) { }
            }
            return options;
        }, options -> {
            if (options.isEmpty()) {
                if (shell == null && !DeviceOptions.canWriteLocally(keys[0])) { ui.needShell(); return; }
                ui.tell(name, "No supported changes are needed or available. Existing settings remain untouched.");
                return;
            }
            String[] choices = new String[options.size()];
            boolean[] selected = new boolean[options.size()];
            for (int i = 0; i < choices.length; i++) {
                PresetOption option = options.get(i);
                choices[i] = option.label + "\nCurrent: " + MainActivity.describe(option.key, option.before) +
                        " -> " + MainActivity.describe(option.key, option.target);
            }
            ui.dialogBuilder().setTitle(name + " / select changes").setMultiChoiceItems(choices, selected,
                    (dialog, index, enabled) -> selected[index] = enabled)
                    .setNegativeButton("Cancel", null).setPositiveButton("Review", (dialog, which) -> {
                List<String> k = new ArrayList<>(), l = new ArrayList<>(), b = new ArrayList<>(), v = new ArrayList<>();
                for (int i = 0; i < selected.length; i++) if (selected[i]) {
                    PresetOption option = options.get(i);
                    if (!ui.needAccess(option.key)) return;
                    k.add(option.key); l.add(option.label); b.add(option.before); v.add(option.target);
                }
                if (k.isEmpty()) return;
                ui.confirm("Apply " + k.size() + " selected changes?", detail + "\n\nPrevious values are saved in Recovery. Android readback is verified; partial failures attempt rollback.",
                        "Apply", () -> ui.task("Applying preset...", () -> ui.state.applyProfile(shell, k.toArray(new String[0]),
                                l.toArray(new String[0]), b.toArray(new String[0]), v.toArray(new String[0])), count -> {
                            ui.render(false); ui.announce("Verified " + count + " setting changes");
                        }));
            }).show();
        });
    }

    private static final class PresetOption {
        final String key, label, before, target;
        PresetOption(String key, String label, String before, String target) {
            this.key = key; this.label = label; this.before = before; this.target = target;
        }
    }

    private void review(String name, String detail, String[] keys, String[] labels, String[] values) {
        for (String key : keys) if (!ui.needAccess(key)) return;
        IOptimizerShell shell = ui.connected() ? ui.shell : null;
        ui.task("Reading current settings…", () -> {
            String[] before = new String[keys.length];
            for (int i = 0; i < keys.length; i++) before[i] = ui.state.read(shell, keys[i]);
            return before;
        }, before -> {
            List<String> changes = new ArrayList<>();
            for (int i = 0; i < keys.length; i++) {
                if (!OptimizerState.equiv(before[i], values[i])) changes.add(labels[i] + " · "
                        + MainActivity.describe(keys[i], before[i]) + " → " + MainActivity.describe(keys[i], values[i]));
            }
            if (changes.isEmpty()) { ui.announce("Already set · " + name); return; }
            String message = String.join("\n", changes);
            if (!detail.isEmpty()) message += "\n\n" + detail;
            ui.confirm("Apply " + name + "?", message + "\n\nThe original values are saved in Recovery.", "Apply", () ->
                    ui.task("Applying " + name + "…", () -> ui.state.applyProfile(shell, keys, labels, before, values), count -> {
                        ui.render(false);
                        ui.announce(count > 0 ? "Saved · " + name : "Already set · " + name);
                    }));
        });
    }

    private void stayAwake() {
        boolean dock = Build.VERSION.SDK_INT >= 33;
        pick(DeviceOptions.STAY_AWAKE, "Stay awake while charging",
                "The screen can remain on for as long as it receives power from a selected source.",
                new String[]{"Off", "USB", "AC", "Wireless", "USB or AC", "Any charger", "Android default"},
                new String[]{"0", "2", "1", "4", "3", dock ? "15" : "7", "null"});
    }

    private void rotation() {
        if (!ui.needAccess(DeviceOptions.ROTATION)) return;
        String[] labels = {"0°", "90°", "180°", "270°"};
        ui.singles("Lock screen rotation", labels, name -> review("Locked screen rotation",
                "Some apps request their own orientation.",
                new String[]{"accelerometer_rotation", DeviceOptions.ROTATION},
                new String[]{"Auto-rotate", "Locked screen rotation"},
                new String[]{"0", Integer.toString(Arrays.asList(labels).indexOf(name))}));
    }

    private void addToggle(LinearLayout section, DeviceOptions.Toggle option) {
        if (!DeviceOptions.available(option)) return;
        ui.gap(section, 7);
        ui.control(section, option.name, option.summary, current(option.id),
                () -> pick(option.id, option.name, option.summary, new String[]{"On", "Off", "Android default"},
                        new String[]{"1", "0", "null"}));
    }

    private void pick(String key, String name, String detail, String[] labels, String[] values) {
        if (!ui.needAccess(key)) return;
        IOptimizerShell shell = ui.connected() ? ui.shell : null;
        ui.task("Reading " + name.toLowerCase(java.util.Locale.ROOT) + "…", () -> ui.state.read(shell, key), before ->
                ui.singles(name + " · " + MainActivity.describe(key, before), labels, label -> {
                    String target = values[Arrays.asList(labels).indexOf(label)];
                    ui.confirm("Apply " + name + "?", label + "\n\n" + detail + "\n\nThe original value is saved in Recovery.",
                            "Apply", () -> ui.task("Applying setting…", () -> ui.state.apply(shell, key, name, before, target), changed -> {
                                ui.render(false);
                                ui.announce(changed.isEmpty() ? "Already set" : "Saved · " + name);
                            }));
                }));
    }

    private String current(String key) {
        try { return MainActivity.describe(key, ui.state.read(key)); }
        catch (SecurityException e) { return null; }
    }

    private void shortcut(LinearLayout card, String title, String detail, String action) {
        ui.gap(card, 7);
        ui.control(card, title, detail, null, () -> ui.settings(action));
    }
}
