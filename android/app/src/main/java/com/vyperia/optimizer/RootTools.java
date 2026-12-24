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
        LinearLayout presets = app.card(app.body);
        app.cardText(presets, "Kernel presets", "Review hardware-compatible changes before applying. Nothing is selected automatically. All changes are verified and backed up for this boot.");
        app.push(presets, app.button("Choose whole-device profile", true, () -> profileChooser(null)));
        app.gap(presets, 8);
        app.push(presets, app.button("Restore saved root values", false, () -> restorePreview(null)));
        for (RootKernel.Section group : snap.groups) {
            LinearLayout card = app.card(app.body);
            app.cardText(card, group.title, group.info);
            if (!group.controls.isEmpty()) {
                app.gap(card,8);
                app.push(card, app.button("Section presets", false, () -> profileChooser(group.title)));
            }
            for (RootKernel.Control ctl : group.controls) {
                Backup old = backup(ctl.key, snap.boot);
                app.gap(card, 9);
                String label = ctl.label + "  ·  " + ctl.format(ctl.value);
                if (old == null) app.push(card, app.button(label, false, () -> edit(group, ctl, null)));
                else app.buttons(card, label, () -> edit(group, ctl, old), "Restore", () -> restore(group, ctl, old));
            }
        }
    }

    private void profileChooser(String section) {
        if (snap == null) return;
        List<String> labels=new ArrayList<>();
        List<Runnable> actions=new ArrayList<>();
        for(RootProfiles.Profile profile:RootProfiles.Profile.values()) {
            List<RootProfiles.Step> steps=RootProfiles.plan(snap,section,profile);
            if(!steps.isEmpty()) MainActivity.add(labels,actions,profile.label+" ("+steps.size()+" candidate changes)",
                    () -> preview(profile.label,profile.description,steps,false));
        }
        MainActivity.add(labels,actions,"Restore saved values",()->restorePreview(section));
        app.choose(section==null?"Kernel profiles":section+" presets","Only supported driver controls are offered. No unsupported renderer or thermal override.",labels,actions);
    }

    private void restorePreview(String section) {
        if(snap==null)return;
        List<RootProfiles.Step> steps=new ArrayList<>();
        for(RootKernel.Section group:snap.groups) {
            if(section!=null&&!section.equals(group.title))continue;
            for(RootKernel.Control ctl:group.controls) {
                Backup old=backup(ctl.key,snap.boot);
                if(old!=null && old.matches(ctl.value) && !old.original.equals(ctl.value) && ctl.supports(old.original))
                    steps.add(new RootProfiles.Step(group.title,ctl,old.original));
            }
        }
        preview("Restore saved root settings","Only current-boot backups with compatible, unchanged values appear. Conflicts can be reviewed using the individual control.",steps,true);
    }

    private void preview(String title,String description,List<RootProfiles.Step> candidates,boolean restoring) {
        if(snap==null)return;
        List<RootProfiles.Step> steps=new ArrayList<>();
        for(RootProfiles.Step step:candidates) {
            Backup old=backup(step.key,snap.boot);
            if(old==null||old.matches(step.before))steps.add(step);
        }
        if(steps.isEmpty()) {app.tell(title,"No compatible changes remain. Refresh the kernel scan or review individual saved conflicts.");return;}
        String boot=snap.boot;
        String[] labels=new String[steps.size()];
        boolean[] selected=new boolean[steps.size()];
        for(int i=0;i<steps.size();i++)labels[i]=steps.get(i).preview;
        android.app.AlertDialog modal=new android.app.AlertDialog.Builder(app)
            .setTitle(title+" - review")
            .setMultiChoiceItems(labels,selected,(d,which,checked)->selected[which]=checked)
            .setNegativeButton("Cancel",null)
            .setNeutralButton("Select all",null)
            .setPositiveButton("Review selected",null).create();
        modal.setOnShowListener(d->modal.getButton(android.app.AlertDialog.BUTTON_POSITIVE).setOnClickListener(v->{
            List<RootProfiles.Step> chosen=new ArrayList<>();
            for(int i=0;i<selected.length;i++)if(selected[i])chosen.add(steps.get(i));
            if(chosen.isEmpty()){app.announce("Choose at least one setting.");return;}
            modal.dismiss();
            StringBuilder details=new StringBuilder(description+"\n\n");
            for(RootProfiles.Step step:chosen)details.append(step.preview).append("\n\n");
            details.append("Only these settings will change. On failure, earlier changes roll back; a failed rollback retains recovery backups. No boot persistence.");
            app.confirm(title+"?",details.toString(),restoring?"Restore":"Apply",()->app.task("Applying reviewed kernel preset...",
                    ()->applyPreset(boot,chosen,restoring),result->showResult(result,(restoring?"Restored ":"Applied ")+chosen.size()+" verified root settings")));
        }));
        modal.show();
        app.styleDialog(modal);
        modal.getButton(android.app.AlertDialog.BUTTON_NEUTRAL).setOnClickListener(v->{
            boolean all=true;
            for(boolean value:selected)if(!value){all=false;break;}
            for(int i=0;i<selected.length;i++){
                selected[i]=!all;
                modal.getListView().setItemChecked(i,!all);
            }
            modal.getButton(android.app.AlertDialog.BUTTON_NEUTRAL).setText(all?"Select all":"Clear all");
        });
    }

    private RootKernel.Snapshot applyPreset(String boot,List<RootProfiles.Step> steps,boolean restoring) throws Exception {
        synchronized(GUARD) {
            final Map<String,String> previous=new java.util.LinkedHashMap<>();
            final Map<String,Backup> staged=new java.util.LinkedHashMap<>();
            final RootKernel.Snapshot[] current={RootKernel.scan()};
            verifyBoot(boot,current[0]);
            // Validate every preview against one fresh snapshot, before touching any value.
            for(RootProfiles.Step step:steps) {
                RootKernel.Control ctl=current[0].find(step.key);
                Backup old=backup(step.key,boot);
                if(ctl==null||!ctl.value.equals(step.before)||!ctl.supports(step.target)||
                        (old!=null&&!old.matches(ctl.value))||
                        (restoring&&(old==null||!old.original.equals(step.target))))
                    throw new IllegalStateException("Kernel or recovery value changed: "+step.label+". Refresh and review.");
            }
            RootProfiles.execute(steps,new RootProfiles.Backend() {
                public void stage(RootProfiles.Step step)throws Exception {
                    current[0]=RootKernel.scan();
                    verifyBoot(boot,current[0]);
                    RootKernel.Control ctl=current[0].find(step.key);
                    if(ctl==null||!ctl.value.equals(step.before)||!ctl.supports(step.target))
                        throw new IllegalStateException("Current value changed: "+step.label);
                    Backup old=backup(step.key,boot);
                    if(old!=null&&!old.matches(ctl.value))throw new IllegalStateException("Recovery conflict: "+step.label);
                    if(restoring&&(old==null||!old.original.equals(step.target)))throw new IllegalStateException("Recovery changed: "+step.label);
                    String original=old==null?step.before:old.original;
                    if(step.key.equals(RootKernel.GPU_CAP)&&Integer.parseInt(step.target)<Integer.parseInt(original))
                        throw new IllegalArgumentException("GPU ceiling cannot exceed original");
                    previous.put(step.key,prefs.getString(step.key,null));
                    Backup pending=new Backup(boot,original,step.before,step.target);
                    staged.put(step.key,pending);
                    save(step.key,pending);
                }
                public void apply(RootProfiles.Step step) {
                    RootKernel.write(current[0],current[0].find(step.key),step.target);
                }
                public void finish(List<RootProfiles.Step> selected)throws Exception {
                    current[0]=RootKernel.scan();
                    verifyBoot(boot,current[0]);
                    SharedPreferences.Editor edit=prefs.edit();
                    for(RootProfiles.Step step:selected) {
                        RootKernel.Control ctl=current[0].find(step.key);
                        if(ctl==null||!ctl.value.equals(step.target))throw new IllegalStateException("Final read-back changed: "+step.label);
                        Backup old=staged.get(step.key);
                        if(old.original.equals(step.target))edit.remove(step.key);
                        else edit.putString(step.key,encode(new Backup(boot,old.original,step.target,"")));
                    }
                    if(!edit.commit())throw new IllegalStateException("Could not finalize root recovery.");
                }
                public void rollback(RootProfiles.Step step)throws Exception {
                    if(!staged.containsKey(step.key))return; // Staging failed before journaling.
                    // Preserve the pending journal even if finalization reached memory but failed disk commit.
                    save(step.key,staged.get(step.key));
                    RootKernel.Snapshot latest=RootKernel.scan();
                    verifyBoot(boot,latest);
                    RootKernel.Control ctl=latest.find(step.key);
                    if(ctl==null || (!ctl.value.equals(step.before)&&!ctl.value.equals(step.target)))
                        throw new IllegalStateException("Driver changed value: "+step.label);
                    if(!ctl.value.equals(step.before))RootKernel.write(latest,ctl,step.before);
                    String old=previous.get(step.key);
                    SharedPreferences.Editor edit=prefs.edit();
                    if(old==null)edit.remove(step.key);else edit.putString(step.key,old);
                    if(!edit.commit())throw new IllegalStateException("Could not restore previous recovery record.");
                }
            });
            return current[0];
        }
    }

    private static void verifyBoot(String boot,RootKernel.Snapshot current) {
        if(!boot.equals(current.boot))throw new IllegalStateException("Android restarted. Scan again.");
    }

    private static String encode(Backup row)throws JSONException {
        return new JSONObject().put("boot",row.boot).put("original",row.original).put("last",row.last).put("pending",row.pending).toString();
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
        if (ctl.key.contains("/tcp_")) info += "\nApplies system-wide and may affect new connections. Lower queue limits may reduce latency but also reduce throughput.";
        if (ctl.key.endsWith("/tcp_mtu_probing")) info += "\nCan recover connections with broken path MTU discovery; does not increase signal strength.";
        if (ctl.key.endsWith("/tcp_fastopen")) info += "\nOnly reduces handshake overhead when the app and remote server support Fast Open.";
        if (ctl.key.endsWith("/watermark_scale_factor")) info += "\nHigher reserve may reduce direct reclaim stalls but leaves less RAM for apps and increases background reclaim.";
        if (ctl.key.endsWith("/dirty_expire_centisecs")) info += "\nShorter expiry flushes old dirty data sooner; may increase storage activity and battery use.";
        if (ctl.key.endsWith("/default_pwrlevel")) info += "\nStarting GPU clock when waking; not a sustained lock. Higher wake clocks may increase heat and power use.";
        if (ctl.key.contains("cpu.uclamp.")) info += "\nApplies to an Android workload group; the scheduler and vendor power service may override it. Higher floors may consume more battery.";
        if (ctl.key.contains("/devfreq/")) info += "\nControls real driver frequency scaling. Raising minimum clocks may consume more power; reducing ceilings can reduce throughput.";
        if (ctl.key.endsWith("/rq_affinity") || ctl.key.endsWith("/nomerges") || ctl.key.endsWith("/io_poll")) info += "\nWorkload-dependent I/O behavior; may trade CPU usage for latency or throughput.";
        if (ctl.key.endsWith("/boost")) info += "\nAllows the driver's advertised boost frequencies, subject to normal clock and manufacturing limits. May increase heat.";
        if (ctl.key.contains("/charge_control_")) info += "\nThe charging driver may enforce a different value. Use native charging protection if the write is rejected.";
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
