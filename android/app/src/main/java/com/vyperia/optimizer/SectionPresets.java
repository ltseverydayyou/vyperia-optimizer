package com.vyperia.optimizer;

import android.os.Build;
import android.hardware.display.DisplayManager;
import android.view.Display;
import android.widget.LinearLayout;
import android.app.AlertDialog;
import java.util.ArrayList;
import java.util.List;
import java.util.TreeSet;

/** Presets describe actual OS policies: no claim that a settings write proves a performance increase. */
final class SectionPresets {
    private final MainActivity ui;
    SectionPresets(MainActivity ui) { this.ui = ui; }

    private static final String[] POWER = {
            "battery_saver", "adaptive_battery_management_enabled", "app_standby_enabled",
            "cached_apps_freezer", "low_power_trigger_level"
    };
    private static final String[] NETWORK = {
            DeviceOptions.DATA_SAVER, "mobile_data_always_on", "wifi_scan_always_enabled",
            "ble_scan_always_enabled", DeviceOptions.WIFI_LOG
    };
    private static final String[] DISPLAY = { DeviceOptions.RATE, DeviceOptions.DISPLAY_SIZE, "disable_window_blurs" };

    void card(String section) {
        LinearLayout card = ui.card(ui.body);
        ui.cardText(card, "Reviewable presets", "See actual supported changes and pick individual settings. Original values are saved for Recovery.");
        ui.gap(card, 8);
        String[] names = names(section);
        for (int i = 0; i < names.length; i++) {
            final int pick = i;
            ui.push(card, ui.button(names[i], true, () -> open(section, pick)));
            ui.gap(card, 6);
        }
        ui.push(card, ui.button("Restore saved " + section + " settings", false, () -> restore(section)));
    }

    private static String[] names(String section) {
        switch (section) {
            case "Battery": return new String[]{"Gaming / full power policy", "Adaptive efficiency", "Battery saver"};
            case "Network": return new String[]{"Metered data efficiency", "Fast network handoff", "Avoid unnecessary radio activity"};
            case "Display": return new String[]{"Smooth display", "Reduce graphics workload", "Battery-friendly display"};
            default: throw new IllegalArgumentException("Unknown section");
        }
    }

    private void open(String section, int preset) {
        if (!ui.needShell()) return;
        IOptimizerShell shell = ui.shell;
        int[] rates = rates();
        ui.task("Checking supported preset controls...", () -> discover(shell, section, preset, rates),
                rows -> select(shell, section, names(section)[preset], rows));
    }

    private int[] rates() {
        Display panel = ui.getSystemService(DisplayManager.class).getDisplay(Display.DEFAULT_DISPLAY);
        if (panel == null) return new int[0];
        TreeSet<Integer> set = new TreeSet<>();
        Display.Mode current = panel.getMode();
        for (Display.Mode m : panel.getSupportedModes()) {
            if (m.getPhysicalWidth() == current.getPhysicalWidth() && m.getPhysicalHeight() == current.getPhysicalHeight())
                set.add(Math.round(m.getRefreshRate()));
        }
        int[] out = new int[set.size()];
        int at = 0;
        for (int rate : set) out[at++] = rate;
        return out;
    }

    private List<AppPerformanceProfile.Choice> discover(IOptimizerShell shell, String section, int mode, int[] rates) {
        List<AppPerformanceProfile.Choice> rows = new ArrayList<>();
        if ("Battery".equals(section)) {
            add(rows, shell, "battery_saver", mode == 2 ? "Power saver on (may limit speed)" : "Power saver off", mode == 2 ? "1" : "0");
            if (mode != 0) {
                addKnownToggle(rows, shell, "adaptive_battery_management_enabled", "Adaptive Battery (less background work)", "1");
                addKnownToggle(rows, shell, "app_standby_enabled", "App Standby (Android manages inactive apps)", "1");
                if (ui.device.optBoolean("freezer"))
                    add(rows, shell, "cached_apps_freezer", "Cached app freezer (may require restart)", "enabled");
                if (mode == 2) add(rows, shell, "low_power_trigger_level", "Automatic Battery Saver at 25%", "25");
            }
        } else if ("Network".equals(section)) {
            if (mode == 0 && ui.device.optBoolean("dataSaver"))
                add(rows, shell, DeviceOptions.DATA_SAVER, "Data Saver (metered background only)", "1");
            if (mode == 1) {
                addKnownToggle(rows, shell, "mobile_data_always_on", "Keep cellular active for handoff (more battery)", "1");
            } else {
                addKnownToggle(rows, shell, "mobile_data_always_on", "Reduce idle cellular radio activity (slower handoff)", "0");
            }
            if (mode == 2) {
                addKnownToggle(rows, shell, "wifi_scan_always_enabled", "Stop Wi-Fi location scanning when Wi-Fi is off", "0");
                addKnownToggle(rows, shell, "ble_scan_always_enabled", "Stop BLE location scanning when Bluetooth is off", "0");
            }
            if (ui.device.optBoolean("wifiLog"))
                add(rows, shell, DeviceOptions.WIFI_LOG, "Disable extra Wi-Fi diagnostic logging", "0");
        } else if ("Display".equals(section)) {
            if (Build.VERSION.SDK_INT >= 30 && rates.length > 1) {
                int maximum = PresetPolicy.highRate(rates);
                int low = PresetPolicy.lowRate(rates);
                if (mode == 0)
                    add(rows, shell, DeviceOptions.RATE, "Allow display up to " + maximum + " Hz (more power)", "null," + maximum);
                if (mode == 2)
                    add(rows, shell, DeviceOptions.RATE, "Cap display at " + low + " Hz (more battery)", "null," + low);
            }
            if (mode == 1 && ui.device.optBoolean("displaySize")) {
                try {
                    String physical = shell.readOption("display-native-size");
                    add(rows, shell, DeviceOptions.DISPLAY_SIZE, "90% logical render resolution (whole phone)", DisplayOverride.preset(physical, 90));
                } catch (Exception ignored) { }
            }
            if (mode != 0 && ui.device.optBoolean("blur"))
                add(rows, shell, "disable_window_blurs", "Disable supported window blur effects", "1");
        }
        return rows;
    }

    private void addKnownToggle(List<AppPerformanceProfile.Choice> rows, IOptimizerShell shell, String key, String label, String desired) {
        DeviceOptions.Toggle toggle = DeviceOptions.toggle(key);
        if (toggle == null || !DeviceOptions.available(toggle)) return;
        try {
            String before = ui.state.read(shell, key);
            // Do not guess whether a vendor implements an unused Android preference.
            if (!PresetPolicy.knownToggle(before)) return;
            if (!OptimizerState.equiv(before, desired)) rows.add(new AppPerformanceProfile.Choice(key, label, before, desired));
        } catch (Exception ignored) { }
    }

    private void add(List<AppPerformanceProfile.Choice> rows, IOptimizerShell shell, String key, String label, String desired) {
        try {
            String before = ui.state.read(shell, key);
            if (!OptimizerState.equiv(before, desired)) rows.add(new AppPerformanceProfile.Choice(key, label, before, desired));
        } catch (Exception ignored) { }
    }

    private void select(IOptimizerShell shell, String section, String title, List<AppPerformanceProfile.Choice> rows) {
        if (rows.isEmpty()) { ui.tell(title, "Current values match or Android does not expose supported alternatives. Nothing changed."); return; }
        String[] labels = new String[rows.size()];
        boolean[] checked = new boolean[rows.size()];
        for (int i = 0; i < labels.length; i++) {
            AppPerformanceProfile.Choice c = rows.get(i);
            labels[i] = c.label + "\n" + DeviceOptions.description(c.key, c.before) + " -> " + DeviceOptions.description(c.key, c.target);
        }
        ui.dialogBuilder().setTitle(title + " / select settings")
                .setMultiChoiceItems(labels, checked, (dlg, which, selected) -> checked[which] = selected)
                .setNegativeButton("Cancel", null)
                .setPositiveButton("Review", (dlg, which) -> {
                    List<AppPerformanceProfile.Choice> chosen = new ArrayList<>();
                    for (int i = 0; i < labels.length; i++) if (checked[i]) chosen.add(rows.get(i));
                    if (chosen.isEmpty()) return;
                    String detail = section.equals("Battery") ? "Power saver and Android background scheduling affect battery and responsiveness; thermal protections remain active."
                            : section.equals("Network") ? "These are data and radio policies, not a bandwidth amplifier. DNS, VPN and Wi-Fi network selection remain unchanged."
                            : "Display refresh and resolution affect the interface; higher refresh uses more power and cannot override a game's own frame cap.";
                    ui.confirm("Apply " + chosen.size() + " selected settings?", detail + "\n\nRecovery saves originals. Every setting is read back; partial failures trigger rollback.", "Apply",
                            () -> ui.task("Applying preset...", () -> apply(shell, section, chosen),
                                    count -> { ui.render(false); ui.announce("Verified " + count + " setting changes"); }));
                }).show();
    }

    private int apply(IOptimizerShell shell, String section, List<AppPerformanceProfile.Choice> chosen) throws Exception {
        int n = chosen.size();
        String[] keys = new String[n], labels = new String[n], before = new String[n], target = new String[n];
        for (int i = 0; i < n; i++) {
            AppPerformanceProfile.Choice c = chosen.get(i);
            keys[i] = c.key; labels[i] = section + " / " + c.label; before[i] = c.before; target[i] = c.target;
        }
        return ui.state.applyProfile(shell, keys, labels, before, target);
    }

    private void restore(String section) {
        if (!ui.needShell()) return;
        List<OptimizerState.Backup> rows = new ArrayList<>();
        String[] ids = section.equals("Battery") ? POWER : section.equals("Network") ? NETWORK : DISPLAY;
        for (String id : ids) {
            OptimizerState.Backup backup = ui.state.backup(id);
            if (backup != null) rows.add(backup);
        }
        if (rows.isEmpty()) { ui.tell(section, "No saved changes in this section."); return; }
        String[] labels = new String[rows.size()];
        boolean[] selected = new boolean[rows.size()];
        for (int i = 0; i < rows.size(); i++) {
            OptimizerState.Backup b = rows.get(i);
            labels[i] = b.label + "\nRestore: " + DeviceOptions.description(b.key, b.original);
        }
        ui.dialogBuilder().setTitle("Restore selected " + section + " settings")
                .setMultiChoiceItems(labels, selected, (dlg, i, enabled) -> selected[i] = enabled)
                .setNegativeButton("Cancel", null)
                .setPositiveButton("Restore", (dlg, which) -> {
                    IOptimizerShell shell = ui.shell;
                    ui.task("Restoring backed-up settings...", () -> {
                        StringBuilder result = new StringBuilder();
                        for (int i = 0; i < selected.length; i++) if (selected[i]) {
                            OptimizerState.Backup b = rows.get(i);
                            try { ui.state.restore(shell, b); result.append(b.label).append(": restored\n"); }
                            catch (Exception e) { result.append(b.label).append(": not restored; review in Recovery\n"); }
                        }
                        return result.length() == 0 ? "Nothing selected." : result.toString();
                    }, report -> { ui.render(false); ui.tell(section + " / Recovery", report); });
                }).show();
    }
}
