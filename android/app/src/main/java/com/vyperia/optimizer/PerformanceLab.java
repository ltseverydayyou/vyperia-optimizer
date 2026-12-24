package com.vyperia.optimizer;

import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.os.BatteryManager;
import android.os.Build;
import android.os.PowerManager;
import android.widget.LinearLayout;
import org.json.JSONObject;
import java.util.Locale;

final class PerformanceLab {
    private static final String STORE = "performance_lab_v1";
    static void show(MainActivity a) {
        SharedPreferences prefs = a.getSharedPreferences(STORE, Context.MODE_PRIVATE);
        JSONObject last = parse(prefs.getString("last", ""));
        JSONObject base = parse(prefs.getString("baseline", ""));
        LinearLayout c = a.card(a.body);
        a.cardText(c, "Performance lab", "Measure three actual workloads before and after tuning. No guessed scores, no internet test, no background load.");
        a.gap(c, 10);
        if (last == null) {
            a.push(c, a.text("No measurements yet. Your first run becomes the baseline.", 13, a.muted, false));
        } else {
            metric(a, c, "CPU \u00B7 SHA-256", last.optDouble("hash"), baseline(base, "hash"));
            metric(a, c, "Memory \u00B7 8 MiB copy", last.optDouble("copy"), baseline(base, "copy"));
            metric(a, c, "Storage \u00B7 synced write", last.optDouble("write"), baseline(base, "write"));
            a.gap(c, 7);
            double t = last.optDouble("temp", Double.NaN), bt = base == null ? Double.NaN : base.optDouble("temp", Double.NaN);
            String thermal = Double.isFinite(t) ? String.format(Locale.US, "Battery %.1f\u00B0C", t) : "Battery temperature unavailable";
            if (Double.isFinite(t) && Double.isFinite(bt) && Math.abs(t-bt) >= 3)
                thermal += " \u00B7 baseline temperature differs";
            a.push(c, a.text(thermal, 12, a.muted, false));
            a.push(c, a.text("Median of 3 short trials. Rates are microbenchmarks, not predicted game FPS; charge, heat and other apps affect results.", 12, a.muted, false));
        }
        a.gap(c, 10);
        a.push(c, a.button(last == null ? "Run benchmark" : "Run again / compare", true, () ->
                a.confirm("Run local benchmark?", "The test hashes data, copies memory and writes 48 MiB of temporary internal storage in total. It removes its files when done. Avoid running during gameplay.", "Run", () -> a.task("Measuring actual performance...", () -> measure(a), result -> {
                    verify(result);
                    SharedPreferences.Editor ed = prefs.edit().putString("last", result.toString());
                    if (base == null) ed.putString("baseline", result.toString());
                    ed.apply();
                    a.announce("Benchmark complete");
                    a.render(false);
                }))));
        if (last != null) {
            a.gap(c, 8);
            a.push(c, a.button("Use latest as baseline", false, () ->
                    a.confirm("Replace baseline?", "Future tests will compare against your most recent measurement.", "Replace", () -> {
                        prefs.edit().putString("baseline", last.toString()).apply();
                        a.render(false);
                    })));
        }
        GpuPerformanceLab.show(a);
    }
    private static JSONObject parse(String s) {
        try {
            JSONObject j = new JSONObject(s);
            verify(j);
            return j;
        } catch (Exception e) { return null; }
    }
    private static void verify(JSONObject j) {
        for (String k : new String[]{"hash", "copy", "write"}) {
            double n = j.optDouble(k);
            if (!Double.isFinite(n) || n <= 0) throw new IllegalArgumentException("Invalid benchmark reading");
        }
    }
    private static double baseline(JSONObject base, String k) { return base == null ? Double.NaN : base.optDouble(k); }
    private static void metric(MainActivity a, LinearLayout c, String label, double latest, double baseline) {
        a.push(c, a.text(label, 12, a.muted, false));
        String value = String.format(Locale.US, "%,.0f MiB/s", latest);
        if (Double.isFinite(baseline) && baseline > 0) {
            value += String.format(Locale.US, "    %+.1f%% vs baseline", (latest / baseline - 1) * 100);
        }
        a.push(c, a.text(value, 16, a.text, true));
        a.gap(c, 9);
    }
    static BenchmarkCore.Guard guard(Context ctx) {
        PowerManager power = ctx.getSystemService(PowerManager.class);
        return () -> {
            if (Thread.currentThread().isInterrupted()) throw new InterruptedException("Benchmark cancelled");
            if (Build.VERSION.SDK_INT >= 29 && power != null &&
                    power.getCurrentThermalStatus() >= PowerManager.THERMAL_STATUS_SEVERE)
                throw new IllegalStateException("Device is too hot for a meaningful benchmark. Let it cool first.");
            double temp = temperature(ctx);
            if (Double.isFinite(temp) && temp >= 45) throw new IllegalStateException("Battery is hot. Let the device cool before benchmarking.");
        };
    }
    private static JSONObject measure(Context ctx) throws Exception {
        BenchmarkCore.Result r = BenchmarkCore.run(ctx.getCacheDir(), guard(ctx));
        JSONObject j = new JSONObject().put("hash", r.hash).put("copy", r.copy).put("write", r.write).put("time", System.currentTimeMillis());
        double temp = temperature(ctx);
        if (Double.isFinite(temp)) j.put("temp", temp);
        return j;
    }
    private static double temperature(Context ctx) {
        Intent b = ctx.registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
        if (b == null) return Double.NaN;
        int tenths = b.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, Integer.MIN_VALUE);
        return tenths == Integer.MIN_VALUE ? Double.NaN : tenths / 10.0;
    }
}
