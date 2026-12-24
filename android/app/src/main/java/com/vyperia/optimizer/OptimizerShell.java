package com.vyperia.optimizer;

import android.content.Context;
import android.content.Intent;
import android.content.pm.ApplicationInfo;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.os.Binder;
import android.os.Build;
import android.os.Process;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.concurrent.TimeUnit;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import org.json.JSONException;
import org.json.JSONObject;

public final class OptimizerShell extends IOptimizerShell.Stub {
    private static final String BG = "RUN_ANY_IN_BACKGROUND";
    private static final String[] MODES = {"standard", "performance", "battery", "custom"};
    private static final Pattern GAME_MODES = Pattern.compile("current mode: (\\w+), available game modes: \\[([^]]*)\\]");
    private static final Pattern CUSTOM_CONFIG = Pattern.compile("\\[Game Mode:4,Scaling:([^,]+),[^]]*?Fps:([0-9]+)[,\\]]");
    private static final Pattern PACKAGE_BACKGROUND = Pattern.compile("(?m)^[ \\t]*RUN_ANY_IN_BACKGROUND:[ \\t]*(\\w+)");
    private static final Pattern UID_BACKGROUND = Pattern.compile("(?m)^[ \\t]*Uid mode:[ \\t]*RUN_ANY_IN_BACKGROUND:[ \\t]*(\\w+)");
    private static final String METER_ALLOW = "restrict-background-whitelist";
    private static final String METER_DENY = "restrict-background-blacklist";
    private static final Set<String> ANIM = new LinkedHashSet<>(Arrays.asList(AndroidTools.ANIMATIONS));
    private final Context ctx;
    private final int appUid;
    private final String user;

    public OptimizerShell(Context ctx) {
        this.ctx = ctx;
        if (!"com.vyperia.optimizer".equals(ctx.getPackageName())) throw new SecurityException("Unexpected service context.");
        appUid = ctx.getApplicationInfo().uid;
        user = Integer.toString(appUid / 100000);
    }

    @Override public String appState(String pkg, String state) {
        requireApp();
        try {
            checkPackage(pkg, false);
            if (!DeviceOptions.oneOf(state, "disable-user", "enable", "default-state", "disable", "disable-until-used"))
                return "Unsupported package state.";
            return error(run("/system/bin/pm", state, "--user", user, pkg));
        } catch (RuntimeException e) { return message(e); }
    }

    @Override public boolean cacheAvailable() {
        requireApp();
        return run("/system/bin/pm", "help").text.contains("--cache-only");
    }

    @Override public String clearCache(String pkg) {
        requireApp();
        try {
            checkPackage(pkg, false);
            if (!cacheAvailable()) return "Android does not expose a cache-only command.";
            return error(run("/system/bin/pm", "clear", "--user", user, "--cache-only", pkg));
        } catch (RuntimeException e) { return message(e); }
    }

    @Override public String deviceInfo() {
        requireApp();
        try {
            String egl = prop("ro.hardware.egl");
            boolean systemAngle = egl.equals("angle") || packagedAngle();
            List<ResolveInfo> providers = ctx.getPackageManager().queryIntentActivities(
                    new Intent("android.app.action.ANGLE_FOR_ANDROID"), PackageManager.MATCH_SYSTEM_ONLY);
            String production = driverPackage("ro.gfx.driver.0");
            String developer = driverPackage("ro.gfx.driver.1");
            String blur = run("/system/bin/wm", "disable-blur").text.toLowerCase(Locale.ROOT);
            Result wifi = run("/system/bin/cmd", "wifi", "is-verbose-logging");
            return new JSONObject().put("egl", egl).put("vulkan", prop("ro.hardware.vulkan"))
                    .put("angle", Build.VERSION.SDK_INT >= 29 && (systemAngle || providers.size() == 1))
                    .put("native", Build.VERSION.SDK_INT >= 29 && !egl.equals("angle"))
                    .put("production", production).put("developer", developer)
                    .put("allDrivers", get("global", "updatable_driver_all_apps"))
                    .put("forceAngle", get("global", "angle_gl_driver_all_angle").equals("1"))
                    .put("displaySize", DisplayOverride.available())
                    .put("compatScale", Build.VERSION.SDK_INT >= 31 && CompatScale.available())
                    .put("game", Build.VERSION.SDK_INT >= 31 && run("/system/bin/cmd", "game", "help").text.contains("list-modes"))
                    .put("dataSaver", run("/system/bin/cmd", "netpolicy", "help").text.contains("set restrict-background"))
                    .put("blur", blur.contains("supported on device: true"))
                    .put("wifiLog", error(wifi).isEmpty() && DeviceOptions.oneOf(wifi.text.trim(), "enabled", "disabled"))
                    .put("freezer", Build.VERSION.SDK_INT >= 30 && new File("/sys/fs/cgroup/cgroup.controllers").exists())
                    .toString();
        } catch (JSONException e) { throw new IllegalStateException("Unable to read graphics features.", e); }
    }

    @Override public String gameModes(String pkg) {
        requireApp();
        checkGame(pkg);
        return queryModes(pkg)[1];
    }

    @Override public String appAction(String pkg, String action) {
        requireApp();
        try {
            checkPackage(pkg, false);
            switch (action) {
                case "kill-cached":
                    ApplicationInfo target = checkPackage(pkg, false);
                    if (PackageRules.system(target)) return "System apps are not eligible for this action.";
                    return error(run("/system/bin/am", "kill", "--user", user, pkg));
                case "stop": return error(run("/system/bin/am", "force-stop", "--user", user, pkg));
                case "compile": return error(runFor(60, "/system/bin/cmd", "package", "compile", "-m", "speed-profile", pkg));
                case "compile-speed": return error(runFor(90, "/system/bin/cmd", "package", "compile", "-m", "speed", pkg));
                case "compile-reset": return error(runFor(60, "/system/bin/cmd", "package", "compile", "--reset", pkg));
                default: return "Unsupported app action.";
            }
        } catch (RuntimeException e) { return message(e); }
    }

    @Override public String readOption(String id) {
        requireApp();
        if ("perf-gpu-device".equals(id)) {
            JSONObject cap = info();
            return GpuDiagnostics.device(prop("ro.hardware.egl"), prop("ro.hardware.vulkan"),
                    prop("debug.hwui.renderer"), cap.optBoolean("angle"),
                    cap.optString("production"), cap.optString("developer"));
        }
        if ("perf-memory".equals(id)) return PerformanceDiagnostics.memory(
                run("/system/bin/cat", "/proc/meminfo").text,
                run("/system/bin/cat", "/proc/pressure/memory").text);
        if ("perf-thermal".equals(id)) return PerformanceDiagnostics.thermal(
                run("/system/bin/dumpsys", "thermalservice").text);
        if ("perf-wifi".equals(id)) return PerformanceDiagnostics.wifi(
                run("/system/bin/cmd", "wifi", "status").text);
        if (id.equals(DeviceOptions.DISPLAY_SIZE)) return DisplayOverride.read()[1];
        if (id.equals("display-native-size")) return DisplayOverride.read()[0];
        if (id.equals(DeviceOptions.DNS)) return pair("global", DeviceOptions.DNS_KEYS);
        if (id.equals(DeviceOptions.RATE)) return pair("system", DeviceOptions.RATE_KEYS);
        if (id.equals(DeviceOptions.DATA_SAVER)) return dataSaver();
        if (id.equals("cached_apps_freezer")) return get("global", id);
        if (DeviceOptions.developerSetting(id)) return get(DeviceOptions.scope(id), id);
        if (id.equals(DeviceOptions.WIFI_LOG)) {
            String level = output(run("/system/bin/cmd", "wifi", "is-verbose-logging"));
            if (!DeviceOptions.oneOf(level, "enabled", "disabled"))
                throw new IllegalStateException("Android did not report Wi-Fi logging status.");
            return level.equals("enabled") ? "1" : "0";
        }
        String pkg = packageFrom(id);
        if (id.startsWith(DeviceOptions.REMOVAL)) return installedState(pkg);
        ApplicationInfo app = checkPackage(pkg, false);
        if (id.startsWith("perf-gpu:")) return GpuDiagnostics.observed(
                runFor(12, "/system/bin/dumpsys", "gpu").text, pkg,
                runFor(8, "/system/bin/dumpsys", "gfxinfo", pkg).text,
                run("/system/bin/pidof", pkg).text);
        if (id.startsWith("perf-app-memory:")) return PerformanceDiagnostics.appMemory(
                output(run("/system/bin/dumpsys", "meminfo", pkg)));
        if (id.startsWith("perf-app-pss:")) return Long.toString(PerformanceDiagnostics.pss(
                output(run("/system/bin/dumpsys", "meminfo", pkg))));
        if (id.startsWith("perf-dexopt:")) {
            Result report = run("/system/bin/cmd", "package", "art", "dump", pkg);
            if (!error(report).isEmpty() || !report.text.contains("[status="))
                report = run("/system/bin/dumpsys", "package", pkg);
            return PerformanceDiagnostics.dexopt(report.text);
        }
        if (id.startsWith(DeviceOptions.FRAME)) return FrameStats.read(pkg);
        if (id.startsWith(DeviceOptions.ANGLE)) return angleRead(pkg);
        if (id.startsWith(DeviceOptions.DRIVER)) return driverRead(pkg);
        if (id.startsWith(DeviceOptions.GAME)) return queryModes(pkg)[0];
        if (id.startsWith(DeviceOptions.CUSTOM)) return customRead(pkg);
        if (id.startsWith(DeviceOptions.COMPAT)) return CompatScale.read(pkg);
        if (id.startsWith(DeviceOptions.BACK)) return background(pkg);
        if (id.startsWith(DeviceOptions.METERED)) return meteredPolicy(app);
        if (id.startsWith(DeviceOptions.EXEMPT)) return exemption(pkg);
        if (id.startsWith(DeviceOptions.STANDBY)) return standby(pkg);
        throw new IllegalArgumentException("Unsupported Android setting.");
    }

    @Override public String setOption(String id, String value) {
        requireApp();
        try {
            if (id == null || value == null) return "Missing setting value.";
            if ("battery_saver".equals(id)) {
                if (!binary(value)) return "Invalid battery saver value.";
                return error(run("/system/bin/cmd", "power", "set-mode", value));
            }
            if (ANIM.contains(id)) {
                if (!"null".equals(value) && !DeviceOptions.number(value, 0, 20)) return "Invalid animation scale.";
                return put("global", id, value);
            }
            if (DeviceOptions.canWriteLocally(id)) {
                if (!DeviceOptions.localValue(id, value)) return "Invalid system setting value.";
                return put("system", id, value);
            }
            if (id.equals(DeviceOptions.STAY_AWAKE)) {
                if (!value.equals("null") && !(value.matches("[0-9]{1,2}") && Integer.parseInt(value) <= 15))
                    return "Invalid charger selection.";
                return put("global", id, value);
            }
            if (id.equals(DeviceOptions.WIFI_LOG)) {
                if (!binary(value)) return "Invalid Wi-Fi logging value.";
                return error(run("/system/bin/cmd", "wifi", "set-verbose-logging", value.equals("1") ? "enabled" : "disabled"));
            }
            if ("low_power_trigger_level".equals(id)) {
                if (!"null".equals(value) && !(value.matches("[0-9]{1,3}") && Integer.parseInt(value) <= 100))
                    return "Invalid battery level.";
                return put("global", id, value);
            }
            DeviceOptions.Toggle toggle = DeviceOptions.toggle(id);
            if (toggle != null) {
                if (!DeviceOptions.available(toggle) || !"null".equals(value) && !binary(value)) return "Invalid setting value.";
                return put(toggle.scope, id, value);
            }
            if (id.equals("cached_apps_freezer")) {
                if (Build.VERSION.SDK_INT < 30 || !DeviceOptions.oneOf(value, "enabled", "disabled", "device_default", "null"))
                    return "Android does not support that freezer setting.";
                return put("global", id, value);
            }
            if (id.equals(DeviceOptions.DISPLAY_SIZE)) return DisplayOverride.write(value);
            if (id.equals(DeviceOptions.DNS)) return dns(value);
            if (id.equals(DeviceOptions.RATE)) return rates(value);
            if (id.equals(DeviceOptions.DATA_SAVER)) {
                if (!binary(value)) return "Invalid Data Saver setting.";
                return error(run("/system/bin/cmd", "netpolicy", "set", "restrict-background",
                        value.equals("1") ? "true" : "false"));
            }
            String pkg = packageFrom(id);
            if (id.startsWith(DeviceOptions.REMOVAL)) return removeOrRestore(pkg, value);
            ApplicationInfo app = checkPackage(pkg, false);
            if (id.startsWith(DeviceOptions.ANGLE)) return angleWrite(pkg, value);
            if (id.startsWith(DeviceOptions.DRIVER)) return driverWrite(app, value);
            if (id.startsWith(DeviceOptions.GAME)) return gameMode(pkg, value);
            if (id.startsWith(DeviceOptions.CUSTOM)) return customWrite(pkg, value);
            if (id.startsWith(DeviceOptions.COMPAT)) return CompatScale.write(pkg, value);
            if (id.startsWith(DeviceOptions.BACK)) return setBackground(pkg, value);
            if (id.startsWith(DeviceOptions.METERED)) return setMeteredPolicy(app, value);
            if (id.startsWith(DeviceOptions.EXEMPT)) return setExemption(pkg, value);
            if (id.startsWith(DeviceOptions.STANDBY)) return setStandby(pkg, value);
            return "Unsupported setting.";
        } catch (RuntimeException e) { return message(e); }
    }

    private String dns(String value) {
        if (Build.VERSION.SDK_INT < 28) return "Private DNS needs Android 9 or newer.";
        String[] pair = value.split(",", -1);
        if (pair.length != 2 || !DeviceOptions.oneOf(pair[0], "off", "opportunistic", "hostname", "null"))
            return "Invalid Private DNS mode.";
        if (pair[0].equals("hostname") && pair[1].equals("null")) return "A hostname is required.";
        if (!pair[1].equals("null") && !DeviceOptions.host(pair[1]).equalsIgnoreCase(pair[1])) return "Invalid DNS hostname.";
        return writeSettings("global", new String[]{DeviceOptions.DNS_KEYS[1], DeviceOptions.DNS_KEYS[0]},
                new String[]{pair[1], pair[0]});
    }

    private String rates(String value) {
        String[] pair = value.split(",", -1);
        if (Build.VERSION.SDK_INT < 30 || pair.length != 2) return "Refresh rate limits are unavailable.";
        for (String part : pair) if (!part.equals("null") && !DeviceOptions.number(part, 0, 1000))
            return "Invalid refresh rate.";
        if (!pair[0].equals("null") && !pair[1].equals("null") && Double.parseDouble(pair[1]) > 0
                && Double.parseDouble(pair[0]) > Double.parseDouble(pair[1])) return "Minimum exceeds the maximum.";
        return writeSettings("system", DeviceOptions.RATE_KEYS, pair);
    }

    private String angleRead(String pkg) {
        String[] pkgs = comma(get("global", DeviceOptions.ANGLE_KEYS[0]));
        String[] choices = comma(get("global", DeviceOptions.ANGLE_KEYS[1]));
        if (pkgs.length != choices.length) throw new IllegalStateException("Android’s ANGLE lists are out of sync. Review Developer options.");
        int index = Arrays.asList(pkgs).indexOf(pkg);
        return index < 0 ? "auto" : choices[index];
    }

    private String angleWrite(String pkg, String value) {
        if (Build.VERSION.SDK_INT < 29 || !DeviceOptions.oneOf(value, "angle", "native", "default", "auto"))
            return "Unsupported OpenGL ES driver choice.";
        JSONObject cap = info();
        if (cap.optBoolean("forceAngle") && !"auto".equals(value)) return "A system-wide ANGLE override is active.";
        if (value.equals("angle") && !cap.optBoolean("angle")) return "This phone does not expose ANGLE.";
        if (value.equals("native") && !cap.optBoolean("native")) return "This phone only exposes ANGLE.";
        List<String> pkgs = new ArrayList<>(Arrays.asList(comma(get("global", DeviceOptions.ANGLE_KEYS[0]))));
        List<String> vals = new ArrayList<>(Arrays.asList(comma(get("global", DeviceOptions.ANGLE_KEYS[1]))));
        if (pkgs.size() != vals.size()) return "Android’s ANGLE lists are out of sync. Review Developer options.";
        int at = pkgs.indexOf(pkg);
        if (at >= 0) {
            if (value.equals("auto")) { pkgs.remove(at); vals.remove(at); }
            else vals.set(at, value);
        } else if (!value.equals("auto")) {
            pkgs.add(pkg);
            vals.add(value);
        }
        return writeSettings("global", DeviceOptions.ANGLE_KEYS, new String[]{listValue(pkgs), listValue(vals)});
    }

    private String driverRead(String pkg) {
        ArrayList<String> result = new ArrayList<>();
        for (String key : DeviceOptions.DRIVER_KEYS)
            result.add(Arrays.asList(comma(get("global", key))).contains(pkg) ? "1" : "0");
        return String.join(",", result);
    }

    private String driverWrite(ApplicationInfo app, String value) {
        String[] desired = value.split(",", -1);
        if (Build.VERSION.SDK_INT < 29 || desired.length != 3) return "Updatable GPU drivers are unavailable.";
        for (String part : desired) if (!binary(part)) return "Invalid driver choice.";
        JSONObject cap = info();
        String override = cap.optString("allDrivers");
        if (!DeviceOptions.oneOf(override, "0", "null") && !value.equals("0,0,0"))
            return "A system-wide GPU driver override takes priority.";
        if (PackageRules.system(app) && (app.flags & ApplicationInfo.FLAG_UPDATED_SYSTEM_APP) == 0)
            return "Android uses the system driver for this app.";
        if ("1".equals(desired[0]) && cap.optString("production").isEmpty()) return "No production GPU driver is installed.";
        if ("1".equals(desired[1]) && (cap.optString("developer").isEmpty() || !allowsDeveloperDriver(app.packageName)))
            return "The developer driver needs a debuggable app or an app that explicitly opts in.";
        String[] targets = new String[desired.length];
        for (int i = 0; i < desired.length; i++) {
            LinkedHashSet<String> list = new LinkedHashSet<>(Arrays.asList(comma(get("global", DeviceOptions.DRIVER_KEYS[i]))));
            if (desired[i].equals("1")) list.add(app.packageName); else list.remove(app.packageName);
            targets[i] = listValue(list);
        }
        return writeSettings("global", DeviceOptions.DRIVER_KEYS, targets);
    }

    private boolean allowsDeveloperDriver(String pkg) {
        try {
            ApplicationInfo app = ctx.getPackageManager().getApplicationInfo(pkg, PackageManager.GET_META_DATA);
            return (app.flags & ApplicationInfo.FLAG_DEBUGGABLE) != 0
                    || app.metaData != null && app.metaData.getBoolean("com.android.graphics.developerdriver.enable");
        } catch (PackageManager.NameNotFoundException e) { return false; }
    }

    private String[] queryModes(String pkg) {
        checkGame(pkg);
        String raw = output(run("/system/bin/cmd", "game", "list-modes", pkg));
        Matcher match = GAME_MODES.matcher(raw);
        if (!match.find() || !DeviceOptions.oneOf(match.group(1), MODES))
            throw new IllegalStateException("Android did not report any selectable Game Modes.");
        return new String[]{match.group(1), match.group(2).replace(" ", "")};
    }

    private String gameMode(String pkg, String value) {
        if (!Arrays.asList(queryModes(pkg)[1].split(",")).contains(value)) return "That Game Mode is unavailable for this app.";
        return error(run("/system/bin/cmd", "game", "mode", "--user", user, value, pkg));
    }

    private String customRead(String pkg) {
        checkGame(pkg);
        String raw = output(run("/system/bin/cmd", "game", "list-configs", pkg));
        Matcher match = CUSTOM_CONFIG.matcher(raw);
        if (!match.find()) {
            if (raw.contains("Game Mode:4")) throw new IllegalStateException("Android could not read the existing custom profile.");
            return "none";
        }
        String scale = match.group(1).trim();
        float factor = Float.parseFloat(scale);
        return match.group(2) + "," + (factor <= 0 ? GameTuning.FULL : GameTuning.factor(factor));
    }

    private synchronized String customWrite(String pkg, String value) {
        String[] modes = queryModes(pkg);
        if (!Arrays.asList(modes[1].split(",")).contains("custom")) return "Custom Game Mode is unavailable for this app.";
        String before = customRead(pkg);
        boolean reset = GameTuning.NONE.equals(value);
        if ((reset || GameTuning.NONE.equals(before)) && otherGameProfiles(pkg))
            return "This game already has other performance profiles. Android cannot safely create and later remove a separate custom profile here.";
        if (reset && GameTuning.NONE.equals(before)) return "";
        GameTuning target = GameTuning.parse(value);
        String problem = writeCustom(pkg, value);
        try {
            if (problem.isEmpty() && !OptimizerState.equiv(customRead(pkg), reset ? value : target.value()))
                problem = "Android did not keep the requested resolution or FPS cap.";
        } catch (RuntimeException e) {
            if (problem.isEmpty()) problem = message(e);
        }
        if (!problem.isEmpty()) {
            try {
                if (!OptimizerState.equiv(customRead(pkg), before) && !writeCustom(pkg, before).isEmpty())
                    problem += " Review this game in Recovery.";
            } catch (RuntimeException e) { problem += " Review this game in Recovery."; }
        }
        String issue = "";
        try {
            if (!modes[0].equals(queryModes(pkg)[0])) issue = gameMode(pkg, modes[0]);
        } catch (RuntimeException e) { issue = message(e); }
        return problem.isEmpty() ? issue : issue.isEmpty() ? problem : problem + "\n" + issue;
    }

    private String writeCustom(String pkg, String value) {
        if (GameTuning.NONE.equals(value)) return error(run("/system/bin/cmd", "game", "reset", "--user", user, pkg));
        GameTuning tuning = GameTuning.parse(value);
        return error(run("/system/bin/cmd", "game", "set", "--user", user,
                "--fps", Integer.toString(tuning.fps), "--downscale", tuning.scale, pkg));
    }

    private boolean otherGameProfiles(String pkg) {
        String raw = output(run("/system/bin/cmd", "game", "list-configs", pkg));
        for (int mode = 1; mode <= 3; mode++) if (raw.contains("Game Mode:" + mode + ",")) return true;
        return false;
    }

    private String background(String pkg) {
        String raw = output(run("/system/bin/cmd", "appops", "get", "--user", user, pkg, BG));
        Matcher uid = UID_BACKGROUND.matcher(raw);
        if (uid.find() && !uid.group(1).equals("default"))
            throw new IllegalStateException("A device-level background policy for this app takes priority.");
        Matcher found = PACKAGE_BACKGROUND.matcher(raw);
        if (found.find() && DeviceOptions.oneOf(found.group(1), "allow", "ignore", "deny", "default", "foreground"))
            return found.group(1);
        if (raw.contains("No operations") || raw.contains("Default mode:")) return "default";
        throw new IllegalStateException("Android did not report an app background mode.");
    }

    private String setBackground(String pkg, String mode) {
        if (!DeviceOptions.oneOf(mode, "allow", "ignore", "deny", "default", "foreground")) return "Invalid background mode.";
        if (background(pkg).equals(mode)) return "";
        return error(run("/system/bin/cmd", "appops", "set", "--user", user, pkg, BG, mode));
    }

    private String dataSaver() {
        String raw = output(run("/system/bin/cmd", "netpolicy", "get", "restrict-background"));
        if (raw.endsWith(": enabled")) return "1";
        if (raw.endsWith(": disabled")) return "0";
        throw new IllegalStateException("Android did not report a Data Saver setting.");
    }

    private String meteredPolicy(ApplicationInfo app) {
        String uid = Integer.toString(app.uid);
        boolean deny = hasMeteredPolicy(METER_DENY, uid);
        boolean allow = hasMeteredPolicy(METER_ALLOW, uid);
        if (deny && allow) throw new IllegalStateException("Android reported conflicting metered data policies for this app.");
        return deny ? "deny" : allow ? "allow" : "default";
    }

    private boolean hasMeteredPolicy(String list, String uid) {
        String raw = output(run("/system/bin/cmd", "netpolicy", "list", list));
        int marker = raw.indexOf(':');
        if (marker < 0) throw new IllegalStateException("Android did not report the app’s metered data policy.");
        String ids = raw.substring(marker + 1).trim();
        if ("none".equals(ids)) return false;
        if (!ids.matches("[0-9]+(?:\\s+[0-9]+)*"))
            throw new IllegalStateException("Android returned an unsupported metered data policy list.");
        return Arrays.asList(ids.split("\\s+")).contains(uid);
    }

    private String setMeteredPolicy(ApplicationInfo app, String value) {
        if (!DeviceOptions.oneOf(value, "allow", "deny", "default")) return "Invalid metered data policy.";
        String previous = meteredPolicy(app);
        if (value.equals(previous)) return "";
        String policy = value.equals("default") ? previous : value;
        return error(run("/system/bin/cmd", "netpolicy", value.equals("default") ? "remove" : "add",
                policy.equals("allow") ? METER_ALLOW : METER_DENY, Integer.toString(app.uid)));
    }

    private String exemption(String pkg) {
        String raw = output(run("/system/bin/cmd", "deviceidle", "whitelist"));
        for (String row : raw.split("\\r?\\n")) {
            String[] parts = row.split(",", -1);
            if (parts.length < 2 || !parts[1].equals(pkg)) continue;
            if (parts[0].equals("system") || parts[0].equals("system-excidle")) return "system";
            if (parts[0].equals("user")) return "1";
        }
        return "0";
    }

    private String setExemption(String pkg, String value) {
        if (!binary(value) || exemption(pkg).equals("system")) return "Android manages this app’s battery exemption.";
        return error(run("/system/bin/cmd", "deviceidle", "whitelist", (value.equals("1") ? "+" : "-") + pkg));
    }

    private String standby(String pkg) {
        if (Build.VERSION.SDK_INT < 28) throw new IllegalStateException("App Standby buckets need Android 9 or newer.");
        String raw = output(run("/system/bin/am", "get-standby-bucket", "--user", user, pkg));
        if (!raw.matches("[0-9]{1,2}")) throw new IllegalStateException("Android did not report an App Standby bucket.");
        return raw;
    }

    private String setStandby(String pkg, String value) {
        if (!DeviceOptions.oneOf(value, "10", "20", "30", "40", "50")
                && !(Build.VERSION.SDK_INT >= 31 && value.equals("45"))) return "That App Standby bucket is managed by Android.";
        return error(run("/system/bin/am", "set-standby-bucket", "--user", user, pkg, value));
    }

    private String installedState(String pkg) {
        ApplicationInfo app = checkPackage(pkg, true);
        if (!PackageRules.system(app)) throw new IllegalArgumentException("Only optional system apps can be restored here.");
        try {
            ctx.getPackageManager().getApplicationInfo(pkg, 0);
            return "installed";
        } catch (PackageManager.NameNotFoundException e) { return "removed"; }
    }

    private String removeOrRestore(String pkg, String value) {
        if (!DeviceOptions.oneOf(value, "removed", "installed")) return "Invalid installation state.";
        if (installedState(pkg).equals(value)) return "";
        if (value.equals("removed")) return error(run("/system/bin/pm", "uninstall", "-k", "--user", user, pkg));
        return error(run("/system/bin/cmd", "package", "install-existing", "--user", user, pkg));
    }

    private ApplicationInfo checkPackage(String pkg, boolean gone) {
        if (!PackageRules.valid(pkg)) throw new IllegalArgumentException("Invalid package name.");
        try {
            int flags = PackageManager.MATCH_DISABLED_COMPONENTS | (gone ? PackageManager.MATCH_UNINSTALLED_PACKAGES : 0);
            ApplicationInfo app = ctx.getPackageManager().getApplicationInfo(pkg, flags);
            if (!PackageRules.manageable(ctx, app, PackageRules.protectedPackages(ctx)))
                throw new IllegalStateException("This app is protected.");
            return app;
        } catch (PackageManager.NameNotFoundException e) { throw new IllegalStateException("The package is unavailable."); }
    }

    private void checkGame(String pkg) {
        if (Build.VERSION.SDK_INT < 31) throw new IllegalStateException("Game Mode needs Android 12 or newer.");
        if (checkPackage(pkg, false).category != ApplicationInfo.CATEGORY_GAME)
            throw new IllegalArgumentException("Android has not classified this app as a game.");
        if (!user.equals(output(run("/system/bin/am", "get-current-user"))))
            throw new IllegalStateException("Game Mode is only available in the phone’s foreground Android user.");
    }

    private String driverPackage(String property) {
        String pkg = prop(property);
        if (!PackageRules.valid(pkg)) return "";
        try { return ctx.getPackageManager().getApplicationInfo(pkg, PackageManager.MATCH_SYSTEM_ONLY).packageName; }
        catch (PackageManager.NameNotFoundException e) { return ""; }
    }

    private static boolean packagedAngle() {
        for (String partition : new String[]{"/system", "/system_ext", "/product", "/vendor"}) {
            for (String abi : new String[]{"/lib64", "/lib"}) {
                if (new File(partition + abi + "/libEGL_angle.so").isFile()
                        || new File(partition + abi + "/egl/libEGL_angle.so").isFile()) return true;
            }
        }
        return false;
    }

    private JSONObject info() {
        try { return new JSONObject(deviceInfo()); }
        catch (JSONException e) { throw new IllegalStateException("Could not read graphics features."); }
    }

    private static String packageFrom(String id) {
        int marker = id.indexOf(':');
        if (marker < 0 || !PackageRules.valid(id.substring(marker + 1))) throw new IllegalArgumentException("Invalid Android setting.");
        return id.substring(marker + 1);
    }
    private static boolean binary(String value) { return value.equals("0") || value.equals("1"); }
    private static String[] comma(String value) { return value.isEmpty() || value.equals("null") ? new String[0] : value.split(",", -1); }
    private static String listValue(java.util.Collection<String> value) { return value.isEmpty() ? "null" : String.join(",", value); }
    private static String prop(String key) { return run("/system/bin/getprop", key).text.trim(); }
    private String pair(String scope, String[] keys) { return get(scope, keys[0]) + "," + get(scope, keys[1]); }
    private String get(String scope, String id) {
        String value = output(run("/system/bin/settings", "--user", user, "get", scope, id));
        return value.isEmpty() ? "null" : value;
    }
    private String put(String scope, String id, String value) {
        return error("null".equals(value)
                ? run("/system/bin/settings", "--user", user, "delete", scope, id)
                : run("/system/bin/settings", "--user", user, "put", scope, id, value));
    }
    private synchronized String writeSettings(String scope, String[] keys, String[] values) {
        String[] previous = new String[keys.length];
        for (int i = 0; i < keys.length; i++) previous[i] = get(scope, keys[i]);
        for (int i = 0; i < keys.length; i++) {
            if (values[i].equals(previous[i])) continue;
            String problem = put(scope, keys[i], values[i]);
            if (!problem.isEmpty()) {
                for (int j = i; j >= 0; j--)
                    if (!put(scope, keys[j], previous[j]).isEmpty()) problem += " Android couldn't restore " + keys[j] + ".";
                return problem;
            }
        }
        return "";
    }

    @Override public void destroy() {
        if (Binder.getCallingUid() != Process.myUid()) requireApp();
        System.exit(0);
    }
    private void requireApp() {
        if (Binder.getCallingUid() != appUid) throw new SecurityException("Vyperia Optimizer only");
    }
    private static String message(RuntimeException e) {
        return e.getMessage() == null ? "Android could not complete this operation." : e.getMessage();
    }
    private static String output(Result result) {
        String failure = error(result);
        if (!failure.isEmpty()) throw new IllegalStateException(failure);
        return result.text.trim();
    }
    private static String error(Result result) {
        String msg = result.text.trim();
        if (result.code == 0 && !msg.startsWith("Failure") && !msg.startsWith("Error:")
                && !msg.startsWith("Exception occurred")) return "";
        return msg.isEmpty() ? "Android returned exit code " + result.code + "." : msg;
    }
    private static Result run(String... cmd) { return runFor(10, cmd); }
    static Result runFor(int seconds, String... cmd) {
        java.lang.Process process = null;
        try {
            process = new ProcessBuilder(cmd).redirectErrorStream(true).start();
            final java.lang.Process current = process;
            ByteArrayOutputStream capture = new ByteArrayOutputStream();
            Thread copy = new Thread(() -> {
                try (InputStream stream = current.getInputStream()) {
                    byte[] buf = new byte[4096];
                    int n;
                    while ((n = stream.read(buf)) != -1) {
                        int remaining = 96 * 1024 - capture.size();
                        if (remaining > 0) capture.write(buf, 0, Math.min(n, remaining));
                    }
                } catch (IOException ignored) { }
            }, "optimizer-command");
            copy.setDaemon(true);
            copy.start();
            if (!current.waitFor(seconds, TimeUnit.SECONDS)) {
                current.destroyForcibly();
                return new Result(-1, "Android did not finish the operation in time.");
            }
            copy.join(1000);
            return new Result(current.exitValue(), new String(capture.toByteArray(), StandardCharsets.UTF_8));
        } catch (IOException e) {
            return new Result(-1, "Android could not start the operation.");
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            return new Result(-1, "The operation was interrupted.");
        } finally {
            if (process != null) process.destroy();
        }
    }

    static final class Result {
        final int code;
        final String text;
        Result(int code, String text) { this.code = code; this.text = text; }
    }
}
