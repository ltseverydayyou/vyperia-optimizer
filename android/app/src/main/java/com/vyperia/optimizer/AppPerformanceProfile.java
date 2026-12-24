package com.vyperia.optimizer;

import android.os.Build;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

/** A selected-only set of documented policy changes, read before review. */
final class AppPerformanceProfile {
    static final class Choice {
        final String key, label, before, target;
        Choice(String key, String label, String before, String target) {
            this.key = key; this.label = label; this.before = before; this.target = target;
        }
    }

    static List<Choice> read(MainActivity ui, IOptimizerShell shell, OptimizerState.App app,
                             boolean conserve) {
        List<Choice> choices = new ArrayList<>();
        String pkg = app.pkg();
        if (TweakTools.isGame(app) && ui.device.optBoolean("game")) {
            try {
                String wanted = conserve ? "battery" : "performance";
                if (Arrays.asList(shell.gameModes(pkg).split(",")).contains(wanted))
                    add(ui, shell, app, choices, DeviceOptions.GAME, "Android Game Mode", wanted);
            } catch (Exception ignored) { }
        }
        // Compatibility scaling remains app-dependent and is independent of Game Mode.
        if (!TweakTools.isGame(app) && ui.device.optBoolean("compatScale")) {
            try {
                String key = DeviceOptions.COMPAT + pkg;
                String before = ui.state.read(shell, key);
                String desired = CompatScale.target(before, 80);
                if (!OptimizerState.equiv(before, desired)) choices.add(new Choice(key,
                        "80% render resolution (reduced graphics workload)", before, desired));
            } catch (Exception ignored) { }
        }
        if (!app.system()) {
            add(ui, shell, app, choices, DeviceOptions.BACK,
                    conserve ? "Restrict app background jobs (may delay notifications)" :
                            "Allow app background work (sync reliability; not higher FPS)",
                    conserve ? "ignore" : "allow");
            if (Build.VERSION.SDK_INT >= 28) {
                try {
                    String key = DeviceOptions.STANDBY + pkg;
                    String before = ui.state.read(shell, key);
                    if (Arrays.asList("10", "20", "30", "40", "45").contains(before)) {
                        String desired = conserve ? "40" : "10";
                        if (!OptimizerState.equiv(before, desired))
                            choices.add(new Choice(key, conserve ? "Rare standby bucket (limit background work)" :
                                    "Active standby bucket (temporary Android priority)", before, desired));
                    }
                } catch (Exception ignored) { }
            }
            if (conserve) {
                try {
                    String key = DeviceOptions.EXEMPT + pkg;
                    String before = ui.state.read(shell, key);
                    if ("1".equals(before))
                        choices.add(new Choice(key, "Restore Android battery optimization", before, "0"));
                } catch (Exception ignored) { }
            }
        }
        return choices;
    }

    private static void add(MainActivity ui, IOptimizerShell shell, OptimizerState.App app,
                            List<Choice> choices, String prefix, String label, String desired) {
        try {
            String key = prefix + app.pkg();
            String before = ui.state.read(shell, key);
            if (!OptimizerState.equiv(before, desired)) choices.add(new Choice(key, label, before, desired));
        } catch (Exception ignored) { }
    }

    static int apply(MainActivity ui, IOptimizerShell shell, OptimizerState.App app,
                     List<Choice> picked) throws Exception {
        int n = picked.size();
        String[] keys = new String[n], labels = new String[n], before = new String[n], desired = new String[n];
        for (int i = 0; i < n; i++) {
            Choice c = picked.get(i);
            keys[i] = c.key;
            labels[i] = app.name + " / " + c.label;
            before[i] = c.before;
            desired[i] = c.target;
        }
        return ui.state.applyProfile(shell, keys, labels, before, desired);
    }
}
