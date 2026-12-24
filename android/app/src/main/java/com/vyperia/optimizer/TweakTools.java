package com.vyperia.optimizer;

import android.app.AlertDialog;
import android.content.pm.ApplicationInfo;
import android.content.pm.ConfigurationInfo;
import android.hardware.display.DisplayManager;
import android.os.Build;
import android.provider.Settings;
import android.text.Editable;
import android.text.InputType;
import android.text.TextWatcher;
import android.view.Display;
import android.widget.ArrayAdapter;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.Spinner;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.TreeSet;
import org.json.JSONObject;

final class TweakTools {
    private final MainActivity ui;

    TweakTools(MainActivity ui) { this.ui = ui; }

    void graphics() {
        LinearLayout card = ui.card(ui.body);
        ConfigurationInfo config = ui.getSystemService(android.app.ActivityManager.class).getDeviceConfigurationInfo();
        int version = 0;
        for (android.content.pm.FeatureInfo feature : ui.getPackageManager().getSystemAvailableFeatures()) {
            if ("android.hardware.vulkan.version".equals(feature.name)) version = Math.max(version, feature.version);
        }
        String vulkan = version == 0 ? "Vulkan unavailable" :
                "Vulkan " + ((version >>> 22) & 0x7f) + "." + ((version >>> 12) & 0x3ff) + "." + (version & 0xfff);
        JSONObject info = ui.device;
        String details = "OpenGL ES " + config.getGlEsVersion() + "  ·  " + vulkan;
        if (ui.connected()) {
            if (!info.optString("egl").isEmpty()) details += "\nSystem EGL: " + info.optString("egl");
            details += info.optBoolean("angle") ? "\nANGLE is available." : "\nAndroid did not report ANGLE support.";
        }
        ui.cardText(card, "Graphics drivers", details);
        ui.gap(card, 8);
        diagnostics(card, "Inspect GPU and renderer support", "perf-gpu-device");
        ui.gap(card, 8);
        ui.push(card, ui.text("For OpenGL ES apps, ANGLE translates rendering to Vulkan. Games that already use Vulkan keep their own renderer.",
                13, ui.muted, false));
        ui.linkShizuku(card);
        if (!ui.connected()) return;
        LinearLayout presets = ui.card(ui.body);
        ui.cardText(presets, "Graphics / app workload presets", "Choose a game or normal app, then review only the supported rendering and scheduling controls. GPU drivers are chosen separately.");
        ui.gap(presets, 8);
        ui.push(presets, ui.button("Choose app performance preset", true, this::pickGraphicsPresetApp));
        LinearLayout compile = ui.card(ui.body);
        ui.cardText(compile, "Profile-guided app compilation", "Compile selected user apps with Android ART's speed-profile compiler. Review each app's resulting compiler status.");
        ui.gap(compile, 8);
        ui.push(compile, ui.button("Select apps to optimize", false, this::batchCompile));
        LinearLayout pick = ui.card(ui.body);
        ui.cardText(pick, "Per-app graphics and Game Mode", "Choose a game or another app to see the options Android offers.");
        ui.gap(pick, 9);
        ui.push(pick, ui.button(ui.onlyGames ? "Showing games · Show all apps" : "Showing all apps · Show games",
                false, () -> { ui.onlyGames = !ui.onlyGames; ui.render(false); }));
        ui.gap(pick, 9);
        EditText search = ui.searchField("Search games or apps", "Search graphics apps", ui.graphicsQuery);
        ui.push(pick, search);
        ui.gap(pick, 8);
        LinearLayout results = ui.column();
        ui.push(pick, results);
        search.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence value, int start, int count, int after) { }
            @Override public void onTextChanged(CharSequence value, int start, int before, int count) {
                ui.graphicsQuery = value.toString();
                graphicsResults(results);
            }
            @Override public void afterTextChanged(Editable value) { }
        });
        graphicsResults(results);
    }

    private void pickGraphicsPresetApp() {
        if (ui.apps == null) { ui.tell("Reading apps", "Wait for installed apps to finish loading."); return; }
        List<OptimizerState.App> eligible = new ArrayList<>();
        for (OptimizerState.App app : ui.apps) if (app.allowed && app.info.enabled && !app.system()) eligible.add(app);
        if (eligible.isEmpty()) { ui.tell("Graphics presets", "No eligible user apps found."); return; }
        AppPicker.single(ui, "Choose app", eligible, this::chooseProfile);
    }

    private void batchCompile() {
        if (!ui.needShell()) return;
        if (ui.apps == null) { ui.tell("Reading apps", "Wait for installed apps to finish loading."); return; }
        List<OptimizerState.App> eligible = new ArrayList<>();
        for (OptimizerState.App app : ui.apps)
            if (app.allowed && app.info.enabled && !app.system()) eligible.add(app);
        if (eligible.isEmpty()) { ui.tell("App compilation", "No eligible user apps found."); return; }
        AppPicker.multiple(ui, "Select up to 5 user apps", eligible, 5, picked ->
                AppPicker.confirm(ui, "Optimize " + picked.size() + " selected apps?",
                        "ART uses collected profiles and may do no compilation if no profile is available. The operation uses CPU and storage and can take several minutes. Each app's compiler status will be read back. No app data is removed.",
                        "Compile profiles", picked, () -> {
                    IOptimizerShell shell = ui.shell;
                    ui.task("Compiling selected profiles...", () -> {
                        StringBuilder result = new StringBuilder();
                        for (OptimizerState.App app : picked) {
                            result.append(app.name).append("\n");
                            try {
                                String issue = shell.appAction(app.pkg(), "compile");
                                if (!issue.isEmpty()) result.append("Failed: ").append(issue);
                                else result.append(shell.readOption("perf-dexopt:" + app.pkg()));
                            } catch (Exception e) { result.append("Could not verify compilation."); }
                            result.append("\n\n");
                        }
                        return result.toString().trim();
                    }, result -> ui.tell("Compilation report", result));
                }));
    }

    private void graphicsResults(LinearLayout results) {
        results.removeAllViews();
        if (ui.apps == null) { ui.push(results, ui.text("Reading installed apps…", 13, ui.muted, false)); return; }
        String query = ui.graphicsQuery.trim().toLowerCase(Locale.ROOT);
        int count = 0;
        for (OptimizerState.App app : ui.apps) {
            if (!app.allowed || !app.info.enabled || ui.onlyGames && !isGame(app) && !pinned(app)
                    || !(app.name + " " + app.pkg()).toLowerCase(Locale.ROOT).contains(query)) continue;
            if (++count > 15) break;
            ui.push(results, ui.appChoice(app, () -> graphicsApp(app)));
            ui.gap(results, 6);
        }
        if (count == 0) ui.push(results, ui.text("No apps match this filter.", 13, ui.muted, false));
        if (count > 15) ui.push(results, ui.text("Narrow your search to see more matches.", 13, ui.muted, false));
    }

    static boolean isGame(OptimizerState.App app) { return app.info.category == ApplicationInfo.CATEGORY_GAME; }

    private boolean pinned(OptimizerState.App app) {
        return ui.getSharedPreferences("graphics-pins", 0).getBoolean(app.pkg(), false);
    }

    void graphicsApp(OptimizerState.App app) {
        if (!ui.needShell()) return;
        List<String> labels = new ArrayList<>();
        List<Runnable> actions = new ArrayList<>();
        JSONObject info = ui.device;
        String pkg = app.pkg();
        MainActivity.add(labels, actions, "Workload profile (review supported controls)", () -> chooseProfile(app));
        MainActivity.add(labels, actions, "Restore app performance settings", () -> restoreAppProfile(app));
        if (Build.VERSION.SDK_INT >= 29 && (info.optBoolean("angle") || info.optBoolean("native")))
            MainActivity.add(labels, actions, "OpenGL ES backend / ANGLE (Vulkan)", () -> angle(app));
        if (Build.VERSION.SDK_INT >= 29 && (!info.optString("production").isEmpty() || !info.optString("developer").isEmpty()))
            MainActivity.add(labels, actions, "GPU driver preference", () -> driver(app));
        if (isGame(app) && info.optBoolean("game")) {
            MainActivity.add(labels, actions, "Game resolution and FPS", () -> game(app, true));
            MainActivity.add(labels, actions, "Choose Game Mode", () -> game(app, false));
        }
        if (info.optBoolean("compatScale") && !isGame(app))
            MainActivity.add(labels, actions, "App render resolution", () -> compatResolution(app));
        if (!isGame(app)) MainActivity.add(labels, actions, pinned(app) ? "Remove from games list" : "Add to games list", () -> {
            ui.getSharedPreferences("graphics-pins", 0).edit().putBoolean(pkg, !pinned(app)).apply();
            ui.render(false);
            ui.announce("Games list updated");
        });
        MainActivity.add(labels, actions, "Background activity", () -> pickRemote(DeviceOptions.BACK + pkg,
                app.name + " - Background activity", new String[]{"Android default", "Restrict", "Allow"},
                new String[]{"default", "ignore", "allow"}, "Restriction can delay notifications and sync."));
        MainActivity.add(labels, actions, "Battery optimization", () -> batteryExemption(app));
        MainActivity.add(labels, actions, "Measure memory & compiler status", () -> appPerformance(app));
        MainActivity.add(labels, actions, "Inspect actual GPU API and rendering", () -> gpuReport(app));
        MainActivity.add(labels, actions, "Compile for speed", () -> action(app, "compile-speed", "Compile for speed",
                "Compile application code for speed. May use additional storage and take time."));
        android.content.Intent launch = ui.getPackageManager().getLaunchIntentForPackage(pkg);
        if (launch != null) {
            MainActivity.add(labels, actions, "Measure FPS and frame times", () -> frameStats(app, launch));
            MainActivity.add(labels, actions, "Restart app", () -> restartGame(app, launch));
        }
        String note = isGame(app) ? "" : "\nNot registered as a game: Android Game Mode and its FPS cap are unavailable. Compatibility scaling is independent.";
        ui.chooseApp(app, app.name, pkg + note + "\nReopen the app after changing graphics settings.", labels, actions);
    }

    private void frameStats(OptimizerState.App app, android.content.Intent launch) {
        ui.confirm("Sample " + app.name + "?", "The app will open. Use it normally for 8 seconds, then return to Vyperia to see the latest compositor frame timings. Menu screens may produce different results from gameplay.", "Start sample", () -> {
            IOptimizerShell shell = ui.shell;
            ui.open(launch, null);
            ui.task("Sampling frame times...", () -> {
                Thread.sleep(8000);
                return shell.readOption(DeviceOptions.FRAME + app.pkg());
            }, result -> ui.tell(app.name + " - Frame sample", result));
        });
    }

    private void compatResolution(OptimizerState.App app) {
        String key = DeviceOptions.COMPAT + app.pkg();
        ui.task("Reading app resolution...", () -> ui.state.read(ui.shell, key), previous -> {
            List<String> labels = new ArrayList<>();
            List<Runnable> actions = new ArrayList<>();
            for (int percent = 100; percent >= 30; percent -= percent == 100 ? 10 : 5) {
                String target;
                try { target = CompatScale.target(previous, percent); }
                catch (IllegalArgumentException e) { continue; }
                String label = percent == 100 ? "100% - Android default" : percent + "%";
                MainActivity.add(labels, actions, label + (target.equals(previous) ? " - Current" : ""),
                        () -> apply(key, app.name + " - App render resolution", previous, target,
                                "Android compatibility scaling changes the app buffer size, not the display resolution. Applying or restoring may close the app. Reopen it afterward."));
            }
            ui.chooseApp(app, app.name + " - " + CompatScale.describe(previous),
                    "Choose an Android-supported scaling preset. Game Mode FPS limits are unavailable for unregistered games.", labels, actions);
        });
    }

    private void angle(OptimizerState.App app) {
        String key = DeviceOptions.ANGLE + app.pkg();
        String label = app.name + " · OpenGL ES backend";
        String[] names = {"Android default", "Native OpenGL ES", "ANGLE (Vulkan)"};
        String[] values = {"auto", "native", "angle"};
        List<String> available = new ArrayList<>();
        List<String> choices = new ArrayList<>();
        for (int i = 0; i < names.length; i++) {
            if (i == 1 && !ui.device.optBoolean("native") || i == 2 && !ui.device.optBoolean("angle")) continue;
            available.add(names[i]); choices.add(values[i]);
        }
        if (ui.device.optBoolean("forceAngle")) {
            ui.tell(label, "Android has a system-wide ANGLE override. Review it in Developer options before changing this app.");
            return;
        }
        pickRemote(key, label, available.toArray(new String[0]), choices.toArray(new String[0]),
                "Restart the app to load the new OpenGL ES backend. Recovery can restore the original choice if the app has graphics issues.");
    }

    private void driver(OptimizerState.App app) {
        String key = DeviceOptions.DRIVER + app.pkg();
        String label = app.name + " · GPU driver";
        List<String> names = new ArrayList<>(Arrays.asList("Android default", "System driver"));
        List<String> values = new ArrayList<>(Arrays.asList("0,0,0", "0,0,1"));
        String production = ui.device.optString("production"), developer = ui.device.optString("developer");
        if (!production.isEmpty()) { names.add("Vendor driver"); values.add("1,0,0"); }
        boolean optIn = (app.info.flags & ApplicationInfo.FLAG_DEBUGGABLE) != 0;
        try {
            ApplicationInfo details = ui.getPackageManager().getApplicationInfo(app.pkg(), android.content.pm.PackageManager.GET_META_DATA);
            optIn |= details.metaData != null && details.metaData.getBoolean("com.android.graphics.developerdriver.enable");
        } catch (android.content.pm.PackageManager.NameNotFoundException ignored) { }
        if (!developer.isEmpty() && optIn) { names.add("Developer driver"); values.add("0,1,0"); }
        pickRemote(key, label, names.toArray(new String[0]), values.toArray(new String[0]),
                "Android may limit the installed vendor driver to eligible apps. This setting does not change the game’s graphics API.");
    }

    private void game(OptimizerState.App app, boolean edit) {
        if (!ui.needShell()) return;
        IOptimizerShell shell = ui.shell;
        String pkg = app.pkg();
        ui.task("Reading Game Mode…", () -> {
            String mode = ui.state.read(shell, DeviceOptions.GAME + pkg);
            String modes = shell.gameModes(pkg);
            boolean custom = Arrays.asList(modes.split(",")).contains("custom");
            return new String[]{mode, modes, edit && custom ? ui.state.read(shell, DeviceOptions.CUSTOM + pkg) : null};
        }, values -> {
            if (edit) {
                if (values[2] == null) ui.tell(app.name, "Android does not offer Custom Game Mode for this game.");
                else customGame(app, values[0], values[2]);
                return;
            }
            String[] modes = values[1].split(",");
            String[] display = new String[modes.length];
            for (int i = 0; i < modes.length; i++) display[i] = DeviceOptions.title(modes[i]);
            ui.singles(app.name + " · " + DeviceOptions.title(values[0]) + " mode", display, selected -> {
                String mode = modes[Arrays.asList(display).indexOf(selected)];
                apply(DeviceOptions.GAME + pkg, app.name + " · Game Mode", values[0], mode,
                        "Reopen the game to use the new mode.");
            });
        });
    }

    private void customGame(OptimizerState.App app, String mode, String previous) {
        new GameEditor(ui, app, mode, GameTuning.parse(previous), (tuning, activate) -> {
            String detail = tuning.summary();
            if (!mode.equals("custom")) {
                detail += activate ? "\n\nThis will also switch to Custom Game Mode."
                        : "\n\nThe game will use these settings when you select Custom Game Mode.";
            }
            float factor = Float.parseFloat(tuning.percent());
            if (factor < 10) detail += "\n\nThe game may be hard to read at this size.";
            if (factor > 100) detail += "\n\nRendering above 100% can increase battery and graphics load.";
            ui.confirm("Apply to " + app.name + "?", detail + "\n\nReopen the game to see the change. The old values are saved in Recovery.",
                    "Apply", () -> {
                IOptimizerShell shell = ui.shell;
                ui.task("Applying game settings…", () -> ui.state.applyGame(shell, app.pkg(), app.name, mode, previous, tuning, activate),
                        saved -> ui.announce(saved ? "Saved · " + app.name + " · " + tuning.summary() : "Already set"));
            });
        });
    }

    private void restartGame(OptimizerState.App app, android.content.Intent launch) {
        if (!ui.needShell()) return;
        ui.confirm("Restart " + app.name + "?", "Android will close the game and open it again. Your current session will end.",
                "Restart", () -> {
            IOptimizerShell shell = ui.shell;
            ui.task("Restarting game…", () -> { MainActivity.require(shell.appAction(app.pkg(), "stop")); return launch; },
                    intent -> ui.open(intent, null));
        });
    }

    void appTools(OptimizerState.App app) {
        if (!ui.needShell()) return;
        List<String> labels = new ArrayList<>();
        List<Runnable> actions = new ArrayList<>();
        String pkg = app.pkg();
        MainActivity.add(labels, actions, "Workload profile (review supported controls)", () -> chooseProfile(app));
        MainActivity.add(labels, actions, "Restore app performance settings", () -> restoreAppProfile(app));
        MainActivity.add(labels, actions, "Graphics and Game Mode", () -> graphicsApp(app));
        MainActivity.add(labels, actions, "Background activity", () -> pickRemote(DeviceOptions.BACK + pkg,
                app.name + " · Background activity", new String[]{"Android default", "Restrict", "Allow"},
                new String[]{"default", "ignore", "allow"}, "Restriction can delay notifications and background sync."));
        if (ui.device.optBoolean("dataSaver")) MainActivity.add(labels, actions, "Metered background data", () ->
                pickRemote(DeviceOptions.METERED + pkg, app.name + " · Metered data",
                        new String[]{"Android default", "Restrict background data", "Allow with Data Saver"},
                        new String[]{"default", "deny", "allow"}, "Applies when Android treats the network as metered."));
        MainActivity.add(labels, actions, "Battery optimization", () -> batteryExemption(app));
        if (Build.VERSION.SDK_INT >= 28) MainActivity.add(labels, actions, "App Standby bucket", () ->
                ui.task("Reading App Standby…", () -> ui.state.read(ui.shell, DeviceOptions.STANDBY + pkg), previous -> {
                    List<String> buckets = new ArrayList<>(Arrays.asList("10", "20", "30", "40"));
                    if (Build.VERSION.SDK_INT >= 31) buckets.add("45");
                    if (!buckets.contains(previous) && !previous.equals("50")) {
                        ui.tell(app.name, "Android is managing this app’s standby bucket.");
                        return;
                    }
                    String[] names = new String[buckets.size()];
                    for (int i = 0; i < names.length; i++) names[i] = DeviceOptions.description(DeviceOptions.STANDBY + pkg, buckets.get(i));
                    ui.singles(app.name + " · " + DeviceOptions.description(DeviceOptions.STANDBY + pkg, previous), names, selected -> {
                        String target = buckets.get(Arrays.asList(names).indexOf(selected));
                        apply(DeviceOptions.STANDBY + pkg, app.name + " · App Standby bucket", previous, target,
                                "Android can change the bucket again as you use the app. Lower priority can delay background activity.");
                    });
                }));
        if (app.info.enabled) {
            MainActivity.add(labels, actions, "Measure memory & compiler status", () -> appPerformance(app));
        MainActivity.add(labels, actions, "Inspect actual GPU API and rendering", () -> gpuReport(app));
            if (!app.system()) MainActivity.add(labels, actions, "Reclaim cached process (safe)", () -> reclaimCached(app));
            MainActivity.add(labels, actions, "Compile for speed", () -> action(app, "compile-speed", "Compile for speed",
                    "Compile code for faster execution. Uses extra storage."));
            MainActivity.add(labels, actions, "Reset compiled code", () -> action(app, "compile-reset", "Reset compiled code",
                    "Reset Android compilation artifacts to their installation state. App data is not deleted."));
            MainActivity.add(labels, actions, "Force stop", () -> action(app, "stop", "Force stop",
                    "Android stops the app and its background work until you use it again."));
            MainActivity.add(labels, actions, "Compile app profile", () -> action(app, "compile", "Compile profile",
                    "Ask Android to compile frequently used code. Android may verify the app if it has no profile yet."));
        }
        if (app.system() && ui.state.backup("app:" + pkg) == null)
            MainActivity.add(labels, actions, "Remove for this profile", () -> remove(app));
        ui.chooseApp(app, app.name + " \u00b7 Tools", pkg, labels, actions);
    }

    private void batteryExemption(OptimizerState.App app) {
        String key = DeviceOptions.EXEMPT + app.pkg();
        ui.task("Reading battery optimization…", () -> ui.state.read(ui.shell, key), previous -> {
            if (previous.equals("system")) { ui.tell(app.name, "Android supplies a system battery exemption."); return; }
            ui.singles(app.name + " · " + DeviceOptions.description(key, previous), new String[]{"Android-managed", "Unrestricted"},
                    chosen -> apply(key, app.name + " · Battery optimization", previous,
                            chosen.equals("Unrestricted") ? "1" : "0",
                            "Unrestricted apps can do more background work and use more battery. This setting applies to the package across Android profiles."));
        });
    }

    private void action(OptimizerState.App app, String code, String title, String message) {
        ui.confirm(title + " · " + app.name, message, title, () -> {
            IOptimizerShell shell = ui.shell;
            ui.task(title + "…", () -> {
                MainActivity.require(shell.appAction(app.pkg(), code));
                return app.name;
            }, done -> ui.announce(title + " complete · " + done));
        });
    }

    private void remove(OptimizerState.App app) {
        String key = DeviceOptions.REMOVAL + app.pkg();
        ui.task("Checking package…", () -> ui.state.read(ui.shell, key), previous ->
                apply(key, app.name + " · Installed state", previous, "removed",
                        "Android removes this optional system app from the current user. Recovery uses Android’s existing system copy to reinstall it. Freezing is the more reversible way to keep app data and updates."));
    }

    private void gpuReport(OptimizerState.App app) {
        IOptimizerShell shell = ui.shell;
        ui.task("Inspecting renderer...", () -> shell.readOption("perf-gpu:" + app.pkg()),
                text -> ui.tell(app.name + " / GPU API report", text));
    }

    private void chooseProfile(OptimizerState.App app) {
        if (!ui.needShell()) return;
        ui.singles(app.name + " / Workload profile",
                new String[]{"Rendering / responsiveness", "Reduce background and GPU load"}, name -> {
            IOptimizerShell shell = ui.shell;
            boolean conserve = name.startsWith("Reduce");
            ui.task("Discovering supported changes...", () -> AppPerformanceProfile.read(ui, shell, app, conserve),
                    choices -> reviewProfile(app, shell, choices));
        });
    }

    private void reviewProfile(OptimizerState.App app, IOptimizerShell shell, List<AppPerformanceProfile.Choice> choices) {
        if (choices.isEmpty()) { ui.tell(app.name, "No supported changes are needed or available. Existing settings remain untouched."); return; }
        String[] labels = new String[choices.size()];
        boolean[] selected = new boolean[choices.size()];
        for (int i = 0; i < labels.length; i++) {
            AppPerformanceProfile.Choice row = choices.get(i);
            labels[i] = row.label + "\nCurrent: " + DeviceOptions.description(row.key, row.before)
                    + " -> " + DeviceOptions.description(row.key, row.target);
        }
        ui.dialogBuilder().setTitle("Select individual changes")
                .setMultiChoiceItems(labels, selected, (dialog, index, enabled) -> selected[index] = enabled)
                .setNegativeButton("Cancel", null)
                .setPositiveButton("Review", (dialog, which) -> {
                    List<AppPerformanceProfile.Choice> chosen = new ArrayList<>();
                    for (int i = 0; i < selected.length; i++) if (selected[i]) chosen.add(choices.get(i));
                    if (chosen.isEmpty()) return;
                    ui.confirm("Apply " + chosen.size() + " selected changes?",
                            "Vyperia saves previous values and verifies every change. It attempts rollback if an operation fails. Background restrictions may delay notifications, and Android can change standby priority again. Render resolution or mode changes may affect or restart the app. Actual performance depends on workload.",
                            "Apply profile", () -> ui.task("Applying app profile...",
                                    () -> AppPerformanceProfile.apply(ui, shell, app, chosen),
                                    count -> ui.announce("Verified " + count + " setting changes")));
                }).show();
    }

    private void restoreAppProfile(OptimizerState.App app) {
        if (!ui.needShell()) return;
        String suffix = ":" + app.pkg();
        List<OptimizerState.Backup> records = new ArrayList<>();
        for (OptimizerState.Backup backup : ui.state.backups()) {
            if (backup.key.endsWith(suffix) && (backup.key.startsWith(DeviceOptions.ANGLE)
                    || backup.key.startsWith(DeviceOptions.DRIVER) || backup.key.startsWith(DeviceOptions.GAME)
                    || backup.key.startsWith(DeviceOptions.CUSTOM) || backup.key.startsWith(DeviceOptions.COMPAT)
                    || backup.key.startsWith(DeviceOptions.BACK) || backup.key.startsWith(DeviceOptions.METERED)
                    || backup.key.startsWith(DeviceOptions.EXEMPT) || backup.key.startsWith(DeviceOptions.STANDBY)))
                records.add(backup);
        }
        if (records.isEmpty()) { ui.tell(app.name, "No saved performance changes for this app."); return; }
        // Restore custom Game Mode selection before its intervention configuration.
        records.sort(java.util.Comparator.comparingInt(r -> r.key.startsWith(DeviceOptions.GAME) ? 0 : r.key.startsWith(DeviceOptions.CUSTOM) ? 2 : 1));
        String[] names = new String[records.size()];
        boolean[] selected = new boolean[records.size()];
        for (int i = 0; i < names.length; i++) {
            OptimizerState.Backup b = records.get(i);
            names[i] = b.label + "\nRestore: " + DeviceOptions.description(b.key, b.original);
        }
        ui.dialogBuilder().setTitle("Restore selected app settings")
                .setMultiChoiceItems(names, selected, (dialog, index, enabled) -> selected[index] = enabled)
                .setNegativeButton("Cancel", null)
                .setPositiveButton("Restore", (dialog, which) -> {
                    IOptimizerShell shell = ui.shell;
                    ui.task("Restoring backed-up settings...", () -> {
                        StringBuilder result = new StringBuilder();
                        for (int i = 0; i < selected.length; i++) if (selected[i]) {
                            OptimizerState.Backup b = records.get(i);
                            try { ui.state.restore(shell, b); result.append(b.label).append(": restored\n"); }
                            catch (Exception e) { result.append(b.label).append(": not restored; review in Recovery\n"); }
                        }
                        return result.length() == 0 ? "No settings selected." : result.toString();
                    }, message -> ui.tell(app.name + " / Recovery", message));
                }).show();
    }

    private void diagnostics(LinearLayout card, String title, String key) {
        ui.push(card, ui.button(title, false, () -> {
            if (!ui.needShell()) return;
            IOptimizerShell shell = ui.shell;
            ui.task("Reading " + title + "...", () -> shell.readOption(key),
                    report -> ui.tell(title, report));
        }));
        ui.gap(card, 6);
    }

    private void appPerformance(OptimizerState.App app) {
        String pkg = app.pkg();
        IOptimizerShell shell = ui.shell;
        ui.task("Reading app performance...", () -> shell.readOption("perf-app-memory:" + pkg)
                        + "\n\nART compiler status:\n" + shell.readOption("perf-dexopt:" + pkg),
                report -> ui.tell(app.name + " \u00B7 Performance", report));
    }

    private void reclaimCached(OptimizerState.App app) {
        ui.confirm("Reclaim cached " + app.name + "?", "Android only kills background processes it considers safe to reclaim. Active services remain protected and the app can start again normally. This is not a permanent RAM boost.", "Reclaim cached process", () -> {
            IOptimizerShell shell = ui.shell;
            String key = "perf-app-pss:" + app.pkg();
            ui.task("Reclaiming cached process...", () -> {
                long before = Long.parseLong(shell.readOption(key));
                if (before == 0) return "No running process reported.";
                if (before < 0) return "Android could not report memory. Nothing changed.";
                MainActivity.require(shell.appAction(app.pkg(), "kill-cached"));
                Thread.sleep(1000);
                long after = Long.parseLong(shell.readOption(key));
                if (after < 0) return "Android accepted the safe reclaim request; memory readback unavailable.";
                return String.format(Locale.ROOT, "Reported PSS before: %.1f MiB\nReported PSS after: %.1f MiB\nDifference: %.1f MiB\n\nIf Android considers the app active or restarts it, memory may not decrease.", before/1024.0, after/1024.0, (before-after)/1024.0);
            }, report -> ui.tell(app.name + " \u00B7 Reclaim result", report));
        });
    }

    void power() {
        LinearLayout access = ui.card(ui.body);
        ui.cardText(access, "Battery controls", "Review Battery Saver, standby, and the radios that remain active in the background.");
        ui.linkShizuku(access);
        new SectionPresets(ui).card("Battery");
        LinearLayout telemetry = ui.card(ui.body);
        ui.cardText(telemetry, "System performance diagnostics", "Read real kernel memory pressure and Android thermal status. No settings are changed.");
        ui.gap(telemetry, 8);
        diagnostics(telemetry, "Memory pressure & swap", "perf-memory");
        diagnostics(telemetry, "Thermal status & temperatures", "perf-thermal");
        LinearLayout manual = ui.card(ui.body);
        String saver = ui.state.read("battery_saver");
        ui.cardText(manual, "Battery Saver", saver.equals("1") ? "On" : "Off");
        ui.gap(manual, 8);
        ui.buttons(manual, saver.equals("1") ? "Turn off" : "Turn on",
                () -> apply("battery_saver", "Battery Saver", saver, saver.equals("1") ? "0" : "1", ""),
                "Android battery settings", () -> ui.settings(Settings.ACTION_BATTERY_SAVER_SETTINGS));
        ui.gap(manual, 8);
        String id = "low_power_trigger_level", current = ui.state.read(id);
        ui.push(manual, ui.button("Battery Saver threshold · " + DeviceOptions.description(id, current), false,
                () -> {
                    if (!ui.needShell()) return;
                    String[] names = {"Off", "5%", "10%", "15%", "20%", "25%", "30%", "40%", "50%", "Custom percentage"};
                    java.util.function.Consumer<String> set = value -> apply(id, "Battery Saver threshold", current, value,
                            "On compatible Android builds, Battery Saver can turn on at the selected battery percentage.");
                    ui.singles("Battery Saver threshold", names, selected -> {
                        if (selected.equals("Custom percentage")) {
                            ui.enterNumber("Battery Saver threshold", "Percentage (0 for off)", current.equals("null") ? "0" : current,
                                    true, input -> Integer.toString(DeviceOptions.integer(input, 0, 100, "Enter a whole percentage from 0 to 100.")), set);
                        } else set.accept(selected.equals("Off") ? "0" : selected.replace("%", ""));
                    });
                }));
        toggles(DeviceOptions.POWER);
        if (ui.connected() && ui.device.optBoolean("freezer")) {
            LinearLayout box = ui.card(ui.body);
            ui.cardText(box, "Cached app freezer", "Pause cached processes when Android supports it. A restart may be required.");
            ui.gap(box, 8);
            ui.push(box, ui.button("Choose freezer setting", false, () -> pickRemote("cached_apps_freezer", "Cached app freezer",
                    new String[]{"Android default", "Enabled", "Disabled"}, new String[]{"device_default", "enabled", "disabled"},
                    "Android applies this to cached processes across the phone.")));
        }
    }

    void network() {
        LinearLayout access = ui.card(ui.body);
        ui.cardText(access, "Network", "Use Android’s Private DNS or adjust radio scanning and handoff behavior.");
        ui.linkShizuku(access);
        new SectionPresets(ui).card("Network");
        LinearLayout telemetry = ui.card(ui.body);
        ui.cardText(telemetry, "Wi-Fi radio diagnostics", "Actual RSSI, TX/RX link rates and retry rate. Useful when identifying a weak or congested network.");
        ui.gap(telemetry, 8);
        diagnostics(telemetry, "Measure Wi-Fi link", "perf-wifi");
        if (ui.connected() && ui.device.optBoolean("dataSaver")) {
            LinearLayout data = ui.card(ui.body);
            ui.cardText(data, "Data Saver", "Limit background data on metered networks.");
            ui.gap(data, 8);
            ui.push(data, ui.button("Change Data Saver", false, () -> pickRemote(DeviceOptions.DATA_SAVER, "Data Saver",
                    new String[]{"On", "Off"}, new String[]{"1", "0"}, "Manage exceptions in each app’s tools.")));
        }
        if (Build.VERSION.SDK_INT >= 28) {
            LinearLayout card = ui.card(ui.body);
            ui.cardText(card, "Private DNS", "Choose automatic mode, a DNS-over-TLS provider, or your own hostname.");
            ui.gap(card, 9);
            ui.buttons(card, "Choose provider", this::privateDns,
                    "Android network settings", () -> ui.settings(Settings.ACTION_WIRELESS_SETTINGS));
        }
        toggles(Arrays.copyOfRange(DeviceOptions.POWER, 2, DeviceOptions.POWER.length));
        LinearLayout tools = ui.card(ui.body);
        ui.cardText(tools, "Connection settings", "Open Android’s Wi-Fi settings or data usage controls.");
        ui.gap(tools, 9);
        ui.buttons(tools, "Wi-Fi settings", () -> ui.settings(Settings.ACTION_WIFI_SETTINGS),
                "Data usage", () -> ui.settings(Settings.ACTION_DATA_USAGE_SETTINGS));
    }

    private void privateDns() {
        if (!ui.needShell()) return;
        ui.task("Reading Private DNS…", () -> ui.state.read(ui.shell, DeviceOptions.DNS), previous -> {
            String suffix = previous.indexOf(',') >= 0 ? previous.substring(previous.indexOf(',') + 1) : "null";
            String[] names = {"Automatic", "Off", "Cloudflare", "Google", "Quad9", "AdGuard", "Custom hostname"};
            String[] hosts = {"", "", "one.one.one.one", "dns.google", "dns.quad9.net", "dns.adguard-dns.com"};
            ui.singles("Private DNS · " + DeviceOptions.description(DeviceOptions.DNS, previous), names, name -> {
                int i = Arrays.asList(names).indexOf(name);
                if (i == 6) {
                    EditText input = ui.searchField("dns.example.com", "Private DNS hostname", "");
                    input.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
                    LinearLayout content = ui.column();
                    content.setPadding(ui.dp(22), ui.dp(10), ui.dp(22), 0);
                    ui.push(content, input);
                    ui.dialogBuilder().setTitle("Private DNS hostname").setView(content)
                            .setNegativeButton("Cancel", null).setPositiveButton("Review", (d, n) -> {
                                try { dnsApply(previous, "hostname," + DeviceOptions.host(input.getText().toString())); }
                                catch (IllegalArgumentException e) { ui.tell("Invalid hostname", "Enter a provider hostname such as dns.google."); }
                            }).show();
                } else dnsApply(previous, i == 0 ? "opportunistic," + suffix : i == 1 ? "off," + suffix : "hostname," + hosts[i]);
            });
        });
    }

    private void dnsApply(String previous, String value) {
        apply(DeviceOptions.DNS, "Private DNS", previous, value,
                "Android uses the provider for encrypted DNS. A blocked or unreachable provider can interrupt DNS resolution. You can restore the previous provider offline.");
    }

    void display() {
        LinearLayout access = ui.card(ui.body);
        ui.cardText(access, "Display and input", "Available modes depend on your screen and phone manufacturer.");
        ui.linkShizuku(access);
        new SectionPresets(ui).card("Display");
        Set<Integer> rates = new TreeSet<>();
        Display panel = ui.getSystemService(DisplayManager.class).getDisplay(Display.DEFAULT_DISPLAY);
        if (panel != null) {
            Display.Mode active = panel.getMode();
            for (Display.Mode mode : panel.getSupportedModes())
                if (mode.getPhysicalWidth() == active.getPhysicalWidth() && mode.getPhysicalHeight() == active.getPhysicalHeight())
                    rates.add(Math.round(mode.getRefreshRate()));
            LinearLayout card = ui.card(ui.body);
            ui.cardText(card, "Refresh rate", Math.round(active.getRefreshRate()) + " Hz current  ·  " + rates.toString().replaceAll("[\\[\\]]", "") + " Hz supported");
            ui.gap(card, 8);
            if (Build.VERSION.SDK_INT >= 30 && rates.size() > 1) ui.push(card, ui.button("Set refresh rate limits", true, () -> refreshRates(rates)));
            ui.gap(card, 6);
            ui.push(card, ui.button("Android display settings", false, () -> ui.settings(Settings.ACTION_DISPLAY_SETTINGS)));
        }
        if (ui.connected() && ui.device.optBoolean("displaySize") && panel != null) {
            LinearLayout resolution = ui.card(ui.body);
            ui.cardText(resolution, "System render resolution", "Lower the logical display resolution across the phone. Unlike per-app scaling, this affects the entire interface.");
            ui.gap(resolution, 8);
            ui.push(resolution, ui.button("Choose display resolution", false, () -> {
                IOptimizerShell shell = ui.shell;
                ui.task("Reading display resolution...", () -> new String[]{
                        shell.readOption("display-native-size"), ui.state.read(shell, DeviceOptions.DISPLAY_SIZE)}, sizes -> {
                    String physical = sizes[0], previous = sizes[1];
                    List<String> labels = new ArrayList<>();
                    List<Runnable> actions = new ArrayList<>();
                    for (int percent : new int[]{100,90,80,70,60,50}) {
                        String target;
                        try { target = DisplayOverride.preset(physical, percent); }
                        catch (IllegalArgumentException e) { continue; }
                        String name = percent + "% - " + (target.equals(DisplayOverride.DEFAULT) ? physical : target);
                        MainActivity.add(labels, actions, name + (target.equals(previous) ? " - Current" : ""),
                                () -> apply(DeviceOptions.DISPLAY_SIZE, "System render resolution", previous, target,
                                        "This changes the entire display. Restore from Recovery to return to the previous resolution."));
                    }
                    ui.choose("System render resolution", "Current: " + DeviceOptions.description(DeviceOptions.DISPLAY_SIZE, previous), labels, actions);
                });
            }));
        }
        LinearLayout fonts = ui.card(ui.body);
        String prior = ui.state.read("font_scale");
        ui.cardText(fonts, "Text size", DeviceOptions.description("font_scale", prior));
        ui.gap(fonts, 8);
        ui.push(fonts, ui.button("Choose text size", false, () -> {
            if (!ui.needAccess("font_scale")) return;
            String[] names = {"85%", "100%", "115%", "130%", "150%"};
            String[] values = {".85", "1", "1.15", "1.30", "1.50"};
            ui.singles("Android text size", names, chosen -> apply("font_scale", "Text size", prior,
                    values[Arrays.asList(names).indexOf(chosen)].replaceFirst("^\\.", "0."),
                    "Android applies this font preference across the phone."));
        }));
        toggles(DeviceOptions.DISPLAY);
    }

    private void refreshRates(Set<Integer> rates) {
        if (!ui.needShell()) return;
        List<String> names = new ArrayList<>(), vals = new ArrayList<>();
        names.add("Android default"); vals.add("null");
        for (int hz : rates) { names.add(hz + " Hz"); vals.add(Integer.toString(hz)); }
        ui.task("Reading refresh limits…", () -> ui.state.read(ui.shell, DeviceOptions.RATE), previous -> {
            String[] current = previous.split(",", -1);
            String[] display = names.toArray(new String[0]), values = vals.toArray(new String[0]);
            twoChoices("Refresh rate limits", "Minimum", display, valueIndex(values, current[0]),
                    "Maximum", display, valueIndex(values, current[1]), (min, max) -> {
                        if (min > 0 && max > 0 && min > max) { ui.tell("Invalid range", "Choose a minimum at or below the maximum."); return; }
                        apply(DeviceOptions.RATE, "Display refresh rate", previous, values[min] + "," + values[max],
                                "A higher minimum can increase power use. Android can still adjust refresh rate for battery, thermal and app needs.");
                    });
        });
    }

    private void toggles(DeviceOptions.Toggle[] options) {
        for (DeviceOptions.Toggle option : options) {
            if (!DeviceOptions.available(option)) continue;
            if (option.id.equals("disable_window_blurs") && ui.connected() && !ui.device.optBoolean("blur")) continue;
            LinearLayout card = ui.card(ui.body);
            String old = ui.state.read(option.id);
            ui.cardText(card, option.name, option.summary);
            ui.gap(card, 8);
            ui.push(card, ui.button("Change · " + DeviceOptions.description(option.id, old), false, () -> {
                if (!ui.needAccess(option.id)) return;
                ui.singles(option.name, new String[]{"On", "Off", "Android default"},
                        pick -> apply(option.id, option.name, old, pick.equals("On") ? "1" : pick.equals("Off") ? "0" : "null", option.summary));
            }));
        }
    }

    private void pickRemote(String key, String title, String[] choices, String[] values, String detail) {
        if (!ui.needShell()) return;
        IOptimizerShell shell = ui.shell;
        ui.task("Reading " + title + "…", () -> ui.state.read(shell, key), previous ->
                ui.singles(title + "\n" + DeviceOptions.description(key, previous), choices, chosen ->
                        apply(key, title, previous, values[Arrays.asList(choices).indexOf(chosen)], detail)));
    }

    private void apply(String key, String name, String before, String value, String detail) {
        if (!ui.needAccess(key)) return;
        String current = name + " · " + DeviceOptions.description(key, value);
        ui.confirm("Apply setting?", current + (detail.isEmpty() ? "" : "\n\n" + detail) +
                "\n\nRecovery saves the previous value.", "Apply", () -> {
            IOptimizerShell shell = ui.shell;
            ui.task("Applying setting…", () -> ui.state.apply(shell, key, name, before, value), result -> {
                if (key.startsWith(DeviceOptions.REMOVAL)) {
                    ui.apps = null;
                    ui.refreshApps(false);
                } else ui.render(false);
                ui.announce(result.isEmpty() ? "Already set" : "Saved · " + name);
            });
        });
    }

    private void twoChoices(String title, String a, String[] av, int ai, String b, String[] bv, int bi,
                            java.util.function.BiConsumer<Integer,Integer> review) {
        LinearLayout fields = ui.column();
        fields.setPadding(ui.dp(21), ui.dp(10), ui.dp(21), 0);
        ui.push(fields, ui.text(a, 14, ui.text, true));
        Spinner left = select(av, ai);
        ui.push(fields, left);
        ui.gap(fields, 9);
        ui.push(fields, ui.text(b, 14, ui.text, true));
        Spinner right = select(bv, bi);
        ui.push(fields, right);
        ui.dialogBuilder().setTitle(title).setView(fields).setNegativeButton("Cancel", null)
                .setPositiveButton("Review", (dialog, row) -> review.accept(left.getSelectedItemPosition(), right.getSelectedItemPosition()))
                .show();
    }
    private Spinner select(String[] items, int index) {
        Spinner spinner = new Spinner(ui);
        ArrayAdapter<String> adapter = new ArrayAdapter<>(ui, android.R.layout.simple_spinner_dropdown_item, items);
        spinner.setAdapter(adapter);
        spinner.setSelection(index);
        return spinner;
    }
    private static int valueIndex(String[] keys, String value) {
        for (int i = 0; i < keys.length; i++) if (OptimizerState.equiv(keys[i], value)) return i;
        return 0;
    }
}
