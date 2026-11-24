package com.vyperia.optimizer;

import android.content.Context;
import android.content.SharedPreferences;
import android.widget.LinearLayout;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import org.json.JSONException;
import org.json.JSONObject;

final class RootTools {
    private static final Object GUARD = new Object();
    private final MainActivity app;
    private final SharedPreferences prefs;
    private RootKernel.Snapshot snap;
    private boolean checked;

    RootTools(MainActivity app) {
        this.app = app;
        prefs = app.getSharedPreferences("root-recovery", Context.MODE_PRIVATE);
    }

    void show() {
        LinearLayout access = app.card(app.body);
        app.cardText(access, snap == null ? "Root access" : "Root connected",
                snap == null ? "Allow Vyperia Optimizer in KernelSU or your root manager, then check access."
                        : "These controls apply to the current boot. Android and Game Space may update clock limits during use.");
        app.gap(access, 9);
        app.push(access, app.button(snap == null ? "Check root access" : "Refresh kernel controls", true, this::scan));
        if (prefs.getBoolean("auto", false)) {
            app.gap(access, 8);
            app.push(access, app.button("Forget auto-check", false, () -> {
                prefs.edit().putBoolean("auto", false).apply();
                app.render(false);
            }));
        }
        if (snap == null) return;
        if (snap.groups.isEmpty()) {
            app.cardText(app.card(app.body), "No kernel controls found", "This firmware does not expose any of the supported controls.");
            return;
        }
        for (RootKernel.Section group : snap.groups) {
            LinearLayout card = app.card(app.body);
            app.cardText(card, group.title, group.info);
            for (RootKernel.Control ctl : group.controls) {
                Backup old = backup(ctl.key, snap.boot);
                app.gap(card, 9);
                String label = ctl.label + "  ·  " + ctl.format(ctl.value);
                if (old == null) app.push(card, app.button(label, false, () -> edit(group, ctl, null)));
                else app.buttons(card, label, () -> edit(group, ctl, old), "Restore", () -> restore(group, ctl, old));
            }
        }
    }

    boolean cacheAvailable() { return snap != null && snap.cache; }

    void clearCache(OptimizerState.App item) {
        if (!item.allowed) throw new IllegalArgumentException("This app is protected.");
        RootKernel.clearCache(item.pkg(), app.getApplicationInfo().uid / 100000);
    }

    void resume() {
        if (!checked && prefs.getBoolean("auto", false)) check(false);
    }

    private void scan() { check(true); }

    private void check(boolean report) {
        app.task("Reading kernel controls…", () -> {
            try { return RootKernel.scan(); }
            catch (RuntimeException e) {
                if (report) throw e;
                return null;
            }
        }, result -> {
            checked = true;
            if (result != null) {
                prefs.edit().putBoolean("auto", true).apply();
                showResult(result, report ? "Root access verified" : "");
            } else app.announce("Root isn’t available. Check access in your root manager.");
        });
    }

    private void showResult(RootKernel.Snapshot result, String message) {
        snap = result;
        app.render(false);
        app.announce(message);
    }

    private void edit(RootKernel.Section group, RootKernel.Control ctl, Backup old) {
        if (old != null && !old.matches(ctl.value)) { conflict(ctl, old); return; }
        String title = group.title + " · " + ctl.label;
        if (ctl.options.isEmpty()) {
            String label = ctl.key.equals(RootKernel.CLUSTER) ? "Swap read-ahead exponent (0–8)" :
                    "Value (" + ctl.low + "–" + ctl.high + ctl.unit + ")";
            app.enterNumber(title, label, ctl.value, true, raw -> {
                try {
                    String value = Long.toString(Long.parseLong(raw.trim()));
                    if (ctl.supports(value)) return value;
                } catch (NumberFormatException ignored) { }
                throw new IllegalArgumentException("Enter a whole number from " + ctl.low + " to " + ctl.high + ".");
            }, value -> confirm(group, ctl, value, false));
            return;
        }

        List<String> labels = new ArrayList<>();
        List<Runnable> actions = new ArrayList<>();
        String limit = old == null ? ctl.value : old.original;
        for (Map.Entry<String, String> choice : ctl.options.entrySet()) {
            String target = choice.getKey();
            if (ctl.key.equals(RootKernel.GPU_CAP) && Integer.parseInt(target) < Integer.parseInt(limit)) continue;
            MainActivity.add(labels, actions, choice.getValue() + (target.equals(ctl.value) ? "  ·  Current" : ""),
                    () -> confirm(group, ctl, target, false));
        }
        if (labels.isEmpty()) { app.announce("Refresh to check the available kernel values."); return; }
        String info = "Current " + ctl.format(ctl.value);
        if (ctl.key.endsWith("/scaling_governor")) info += "\nThe performance governor can use more power and produce more heat.";
        if (ctl.key.equals(RootKernel.GPU_CAP)) info += "\nLower the GPU ceiling using a clock step advertised by the driver.";
        app.choose(title, info, labels, actions);
    }

    private void restore(RootKernel.Section group, RootKernel.Control ctl, Backup old) {
        if (!old.matches(ctl.value)) { conflict(ctl, old); return; }
        confirm(group, ctl, old.original, true);
    }

    private void conflict(RootKernel.Control ctl, Backup old) {
        app.confirm("Android changed this value", "Current " + ctl.format(ctl.value) + "  ·  Saved original " +
                ctl.format(old.original) + "\nKeep Android’s current value and remove this backup?", "Keep current value",
                () -> app.task("Removing the root backup…", () -> {
                    synchronized (GUARD) {
                        Backup saved = backup(ctl.key, old.boot);
                        if (saved == null || !saved.same(old)) throw new IllegalStateException("The backup changed. Refresh and try again.");
                        save(ctl.key, null);
                    }
                    return RootKernel.scan();
                }, result -> showResult(result, "Kept Android’s current value")));
    }

    private void confirm(RootKernel.Section group, RootKernel.Control ctl, String target, boolean restore) {
        if (!restore && target.equals(ctl.value)) return;
        String title = (restore ? "Restore " : "Apply ") + ctl.label;
        String info = ctl.format(ctl.value) + " → " + ctl.format(target);
        if (ctl.key.equals(RootKernel.CHARGE)) info += "\nPausing battery charging is not bypass charging. Restore before charging; the OEM can override this value.";
        if (ctl.key.equals(RootKernel.GPU_FLOOR) || ctl.key.endsWith("/scaling_min_freq")) info += "\nHigher minimum clocks can increase heat and battery drain. Thermal protection remains enabled.";
        if (ctl.key.contains("/fan_speed_level")) info += "\nGame Space can override the fan level. Keep automatic thermal management active.";
        if (ctl.key.contains("/tcp_")) info += "\nApplies system-wide and may affect new connections.";
        if (ctl.key.equals(RootKernel.CLUSTER)) info += "\n0 reads one page at a time. Each increment doubles the read-ahead window.";
        if (ctl.key.endsWith("/scaling_governor") && target.equals("performance")) info += "\nPerformance can increase power use and temperature.";
        String boot = snap.boot;
        app.confirm(title + "?", group.title + "\n" + info, restore ? "Restore" : "Apply",
                () -> app.task(restore ? "Restoring the kernel value…" : "Applying the kernel value…",
                        () -> change(boot, ctl, target, restore),
                        result -> showResult(result, (restore ? "Restored · " : "Applied · ") + group.title + " · " + ctl.label)));
    }

    private RootKernel.Snapshot change(String boot, RootKernel.Control reviewed, String target, boolean restore) throws JSONException {
        synchronized (GUARD) {
            RootKernel.Snapshot current = RootKernel.scan();
            RootKernel.Control ctl = current.find(reviewed.key);
            if (!current.boot.equals(boot) || ctl == null || !ctl.value.equals(reviewed.value))
                throw new IllegalStateException("The kernel value changed. Refresh and try again.");
            Backup old = backup(ctl.key, boot);
            if (old != null && !old.matches(ctl.value))
                throw new IllegalStateException("Android changed this value. Refresh and review the backup.");
            if (restore && (old == null || !old.original.equals(target)))
                throw new IllegalStateException("The saved backup changed. Refresh and try again.");
            if (target.equals(ctl.value)) {
                if (restore) save(ctl.key, null);
                return current;
            }

            String original = old == null ? ctl.value : old.original;
            if (ctl.key.equals(RootKernel.GPU_CAP) && Integer.parseInt(target) < Integer.parseInt(original))
                throw new IllegalArgumentException("Choose a limit at or below the original GPU clock.");
            if (!ctl.supports(target)) throw new IllegalArgumentException("The kernel no longer advertises this value.");
            save(ctl.key, new Backup(boot, original, ctl.value, target));
            RootKernel.write(current, ctl, target);
            save(ctl.key, target.equals(original) ? null : new Backup(boot, original, target, ""));
            return RootKernel.scan();
        }
    }

    private Backup backup(String key, String boot) {
        String raw = prefs.getString(key, "");
        if (raw.isEmpty()) return null;
        try {
            JSONObject data = new JSONObject(raw);
            String saved = data.getString("boot");
            return saved.equals(boot)
                    ? new Backup(saved, data.getString("original"), data.getString("last"), data.getString("pending"))
                    : null;
        } catch (JSONException e) { throw new IllegalStateException("Vyperia could not read this root backup.", e); }
    }

    private void save(String key, Backup row) throws JSONException {
        SharedPreferences.Editor edit = prefs.edit();
        if (row == null) edit.remove(key);
        else edit.putString(key, new JSONObject().put("boot", row.boot).put("original", row.original)
                .put("last", row.last).put("pending", row.pending).toString());
        if (!edit.commit()) throw new IllegalStateException("Vyperia could not save Root Recovery.");
    }

    private static final class Backup {
        final String boot, original, last, pending;

        Backup(String boot, String original, String last, String pending) {
            this.boot = boot;
            this.original = original;
            this.last = last;
            this.pending = pending;
        }

        boolean matches(String value) { return value.equals(original) || value.equals(last) || value.equals(pending); }

        boolean same(Backup row) {
            return boot.equals(row.boot) && original.equals(row.original) && last.equals(row.last) && pending.equals(row.pending);
        }
    }
}
