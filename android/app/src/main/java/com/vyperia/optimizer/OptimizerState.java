package com.vyperia.optimizer;

import android.app.AppOpsManager;
import android.app.usage.StorageStats;
import android.app.usage.StorageStatsManager;
import android.app.usage.UsageStats;
import android.app.usage.UsageStatsManager;
import android.content.Context;
import android.content.SharedPreferences;
import android.content.pm.ApplicationInfo;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.os.Process;
import android.os.storage.StorageManager;
import android.provider.Settings;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.UUID;
import java.util.concurrent.TimeUnit;
import org.json.JSONException;
import org.json.JSONObject;

final class OptimizerState {
    final Context ctx;
    private final PackageManager pm;
    private final SharedPreferences prefs;

    OptimizerState(Context ctx) {
        this.ctx = ctx;
        pm = ctx.getPackageManager();
        prefs = ctx.getSharedPreferences("recovery", Context.MODE_PRIVATE);
    }
    List<App> apps() {
        Set<String> protect = PackageRules.protectedPackages(ctx);
        List<App> list = new ArrayList<>();
        for (ApplicationInfo item : pm.getInstalledApplications(PackageManager.MATCH_DISABLED_COMPONENTS)) {
            CharSequence label = item.loadLabel(pm);
            list.add(new App(item, label == null ? item.packageName : label.toString(),
                    PackageRules.manageable(ctx, item, protect)));
        }
        list.sort(Comparator.comparing(app -> app.name, String.CASE_INSENSITIVE_ORDER));
        return list;
    }
    boolean hasUsage() {
        AppOpsManager ops = ctx.getSystemService(AppOpsManager.class);
        return ops.checkOpNoThrow(AppOpsManager.OPSTR_GET_USAGE_STATS, Process.myUid(), ctx.getPackageName())
                == AppOpsManager.MODE_ALLOWED;
    }
    Set<String> unusedApps() {
        if (!hasUsage()) return null;
        long now = System.currentTimeMillis();
        long start = now - TimeUnit.DAYS.toMillis(30);
        Map<String, UsageStats> recent = ctx.getSystemService(UsageStatsManager.class).queryAndAggregateUsageStats(start, now);
        if (recent == null || recent.isEmpty()) return null;
        Set<String> result = new HashSet<>();
        for (PackageInfo app : pm.getInstalledPackages(0)) {
            if (app.applicationInfo == null || PackageRules.system(app.applicationInfo)
                    || app.firstInstallTime <= 0 || app.firstInstallTime > start
                    || pm.getLaunchIntentForPackage(app.packageName) == null) continue;
            UsageStats usage = recent.get(app.packageName);
            if (usage == null || usage.getLastTimeUsed() < start) result.add(app.packageName);
        }
        return result;
    }
    StorageStats appStorage(App app) throws Exception {
        StorageStatsManager storage = ctx.getSystemService(StorageStatsManager.class);
        UUID uuid = app.info.storageUuid == null ? StorageManager.UUID_DEFAULT : app.info.storageUuid;
        return storage.queryStatsForPackage(uuid, app.info.packageName, Process.myUserHandle());
    }
    String read(String key) {
        if (key.startsWith("app:")) {
            String pkg = key.substring(4);
            if (!PackageRules.valid(pkg)) throw new IllegalArgumentException("Invalid package.");
            try {
                pm.getApplicationInfo(pkg, PackageManager.MATCH_DISABLED_COMPONENTS);
                return Integer.toString(pm.getApplicationEnabledSetting(pkg));
            } catch (PackageManager.NameNotFoundException e) {
                throw new IllegalStateException("The app is no longer installed.");
            }
        }
        if ("battery_saver".equals(key))
            return ctx.getSystemService(android.os.PowerManager.class).isPowerSaveMode() ? "1" : "0";
        String value;
        switch (DeviceOptions.scope(key)) {
            case "system": value = Settings.System.getString(ctx.getContentResolver(), key); break;
            case "secure": value = Settings.Secure.getString(ctx.getContentResolver(), key); break;
            default: value = Settings.Global.getString(ctx.getContentResolver(), key);
        }
        return value == null ? "null" : value;
    }
    String read(IOptimizerShell shell, String key) throws Exception {
        if (!DeviceOptions.remote(key)) return read(key);
        if (shell == null) throw new IllegalStateException("Connect Shizuku first.");
        String value = shell.readOption(key);
        if (value == null || value.length() > 4096) throw new IllegalStateException("Android did not return a valid setting value.");
        return value;
    }
    String apply(IOptimizerShell shell, String key, String label, String expected, String desired) throws Exception {
        String current = read(shell, key);
        if (!equiv(current, expected)) throw new IllegalStateException("This setting changed. Refresh and try again.");
        if (equiv(current, desired)) return "";
        Backup saved = checkedBackup(key, current);
        Backup staged = new Backup(key, label, saved == null ? current : saved.original, current, desired);
        save(staged);
        try {
            write(shell, key, desired);
            if (!equiv(read(shell, key), desired)) throw new IllegalStateException("Android did not report the requested value.");
            settled(staged, desired);
        } catch (Exception e) {
            try {
                String actual = read(shell, key);
                if (equiv(actual, desired) || equiv(actual, current)) settled(staged, actual);
            } catch (Exception suppressed) { e.addSuppressed(suppressed); }
            throw e;
        }
        return label;
    }
    int applyProfile(IOptimizerShell shell, String[] keys, String[] labels, String[] before, String[] values) throws Exception {
        for (int i = 0; i < keys.length; i++) {
            String current = read(shell, keys[i]);
            if (!equiv(current, before[i])) throw new IllegalStateException(labels[i] + " changed. Review the profile again.");
            checkedBackup(keys[i], current);
        }
        List<Integer> changed = new ArrayList<>();
        int step = 0;
        try {
            for (; step < keys.length; step++) {
                if (!apply(shell, keys[step], labels[step], before[step], values[step]).isEmpty()) changed.add(step);
            }
        } catch (Exception e) {
            List<String> failed = new ArrayList<>();
            try {
                String actual = read(shell, keys[step]);
                if (!equiv(actual, before[step])) failed.add(labels[step]);
            } catch (Exception review) { failed.add(labels[step]); }
            Collections.reverse(changed);
            for (int index : changed) {
                try { apply(shell, keys[index], labels[index], values[index], before[index]); }
                catch (Exception rollback) { failed.add(labels[index]); }
            }
            if (!failed.isEmpty()) throw new IllegalStateException("Review these Android settings: " + String.join(", ", failed) + ".", e);
            throw e;
        }
        return changed.size();
    }

    boolean applyGame(IOptimizerShell shell, String pkg, String label, String mode, String original,
                      GameTuning tuning, boolean activate) throws Exception {
        String modeKey = DeviceOptions.GAME + pkg;
        String tuneKey = DeviceOptions.CUSTOM + pkg;
        if (!equiv(read(shell, modeKey), mode)) throw new IllegalStateException("Game Mode changed. Open the editor again.");
        boolean switchMode = activate && !mode.equals("custom");
        if (switchMode) checkedBackup(modeKey, mode);
        String target = tuning.value();
        boolean tuned = !apply(shell, tuneKey, label + " · Resolution and FPS", original, target).isEmpty();
        if (!switchMode) return tuned;
        try {
            apply(shell, modeKey, label + " · Game Mode", mode, "custom");
        } catch (Exception e) {
            if (tuned) {
                try { apply(shell, tuneKey, label + " · Resolution and FPS", target, original); }
                catch (Exception undo) {
                    e.addSuppressed(undo);
                    throw new IllegalStateException("Custom Game Mode could not start. Review Resolution and FPS in Recovery.", e);
                }
            }
            throw e;
        }
        return true;
    }
    private Backup checkedBackup(String key, String current) {
        Backup saved = backup(key);
        if (saved != null && !saved.matches(current) && !equiv(saved.original, current))
            throw new IllegalStateException("The value changed outside Vyperia. Review its backup in Recovery.");
        return saved;
    }
    void restore(IOptimizerShell shell, Backup backup) throws Exception {
        Backup currentBackup = backup(backup.key);
        if (currentBackup == null) return;
        String current = read(shell, backup.key);
        if (equiv(current, currentBackup.original)) {
            forget(currentBackup.key);
            return;
        }
        if (!currentBackup.matches(current))
            throw new IllegalStateException("The current value differs from Vyperia’s last change. Review it before replacing it.");
        apply(shell, backup.key, backup.label, current, currentBackup.original);
    }
    Backup backup(String key) {
        String raw = prefs.getString(key, null);
        if (raw == null) return null;
        try {
            JSONObject row = new JSONObject(raw);
            return new Backup(key, row.getString("label"), row.getString("original"),
                    row.getString("last"), row.isNull("pending") ? null : row.getString("pending"));
        } catch (JSONException e) {
            throw new IllegalStateException("Recovery could not read " + key + ".", e);
        }
    }
    List<Backup> backups() {
        List<Backup> list = new ArrayList<>();
        for (String id : prefs.getAll().keySet()) {
            Backup row = backup(id);
            if (row != null) list.add(row);
        }
        Collections.sort(list, Comparator.comparing(row -> row.label, String.CASE_INSENSITIVE_ORDER));
        return list;
    }
    void forget(String id) {
        if (!prefs.edit().remove(id).commit()) throw new IllegalStateException("Could not remove the backup.");
    }
    private void settled(Backup row, String actual) throws JSONException {
        if (equiv(actual, row.original)) forget(row.key);
        else save(new Backup(row.key, row.label, row.original, actual, null));
    }
    private void save(Backup row) throws JSONException {
        JSONObject value = new JSONObject().put("label", row.label).put("original", row.original)
                .put("last", row.last).put("pending", row.pending == null ? JSONObject.NULL : row.pending);
        if (!prefs.edit().putString(row.key, value.toString()).commit())
            throw new IllegalStateException("Could not save Recovery. Android settings were left as they were.");
    }
    private void write(IOptimizerShell shell, String key, String value) throws Exception {
        if (shell == null && DeviceOptions.canWriteLocally(key)) {
            if (!DeviceOptions.localValue(key, value)) throw new IllegalArgumentException("Invalid system setting value.");
            if (!Settings.System.canWrite(ctx)) throw new IllegalStateException("Allow system settings changes first.");
            if (!Settings.System.putString(ctx.getContentResolver(), key, value.equals("null") ? null : value))
                throw new IllegalStateException("Android rejected this value.");
            return;
        }
        if (shell == null) throw new IllegalStateException("Connect Shizuku first.");
        String outcome;
        if (key.startsWith("app:")) {
            String command;
            switch (Integer.parseInt(value)) {
                case PackageManager.COMPONENT_ENABLED_STATE_DEFAULT: command = "default-state"; break;
                case PackageManager.COMPONENT_ENABLED_STATE_ENABLED: command = "enable"; break;
                case PackageManager.COMPONENT_ENABLED_STATE_DISABLED: command = "disable"; break;
                case PackageManager.COMPONENT_ENABLED_STATE_DISABLED_USER: command = "disable-user"; break;
                case PackageManager.COMPONENT_ENABLED_STATE_DISABLED_UNTIL_USED: command = "disable-until-used"; break;
                default: throw new IllegalArgumentException("Unknown app state.");
            }
            outcome = shell.appState(key.substring(4), command);
        } else outcome = shell.setOption(key, value);
        if (!outcome.isEmpty()) throw new IllegalStateException(outcome);
    }
    static boolean equiv(String a, String b) {
        if (a == null || b == null) return false;
        if (a.equals(b)) return true;
        if (a.contains(",") && b.contains(",")) {
            String[] x = a.split(",", -1), y = b.split(",", -1);
            if (x.length != y.length) return false;
            for (int i = 0; i < x.length; i++) if (!equiv(x[i], y[i])) return false;
            return true;
        }
        try { return Double.parseDouble(a) == Double.parseDouble(b); }
        catch (NumberFormatException e) { return false; }
    }
    static final class App {
        final ApplicationInfo info;
        final String name;
        final boolean allowed;
        App(ApplicationInfo info, String name, boolean allowed) { this.info = info; this.name = name; this.allowed = allowed; }
        boolean system() { return PackageRules.system(info); }
        String pkg() { return info.packageName; }
    }
    static final class Backup {
        final String key, label, original, last, pending;
        Backup(String key, String label, String original, String last, String pending) {
            this.key = key; this.label = label; this.original = original; this.last = last; this.pending = pending;
        }
        boolean matches(String current) { return equiv(last, current) || equiv(pending, current); }
    }
}
