package com.vyperia.optimizer;

import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.List;
import java.util.Locale;
import java.util.TreeSet;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

final class FrameStats {
    private static final Pattern ID = Pattern.compile("#([0-9]+)$");
    private static final Pattern UI = Pattern.compile("(?m)^(Total frames rendered|Janky frames:|50th percentile:|90th percentile:|95th percentile:|99th percentile:)([^\\r\\n]*)");

    static String read(String pkg) {
        if (!PackageRules.valid(pkg)) throw new IllegalArgumentException("Invalid package.");
        OptimizerShell.Result list = OptimizerShell.runFor(8, "/system/bin/sh", "-c",
                "dumpsys SurfaceFlinger --list | grep -F -- \"$1\"", "sh", pkg);
        List<String> names = new ArrayList<>();
        if (list.code == 0) for (String line : list.text.split("\n")) {
            String name = line.trim();
            if (name.startsWith("RequestedLayerState{")) {
                name = name.substring("RequestedLayerState{".length());
                int meta = name.indexOf(" parentId=");
                if (meta >= 0) name = name.substring(0, meta);
                else if (name.endsWith("}")) name = name.substring(0, name.length()-1);
            }
            if (!name.contains(pkg + "/") || name.contains("InputSink") || name.contains("Background for")
                    || name.startsWith("ActivityRecord") || name.contains("Starting Window")) continue;
            if (name.contains("BLAST") || name.contains("SurfaceView")) names.add(name);
        }
        names.sort(Comparator.<String>comparingInt(n -> n.contains("SurfaceView") && n.contains("BLAST") ? 0 : n.contains("BLAST") ? 1 : 2)
                .thenComparing(Comparator.comparingLong(FrameStats::id).reversed()));
        int checked = 0;
        for (String name : names) {
            if (++checked > 6) break;
            OptimizerShell.Result result = OptimizerShell.runFor(5, "/system/bin/dumpsys", "SurfaceFlinger", "--latency", name);
            if (result.code != 0) continue;
            String summary = summarize(result.text, System.nanoTime());
            if (summary != null) return summary + "\nSurface: " + (name.contains("SurfaceView") ? "Game / SurfaceView" : "App window");
        }
        OptimizerShell.Result gfx = OptimizerShell.runFor(6, "/system/bin/dumpsys", "gfxinfo", pkg);
        Matcher matches = UI.matcher(gfx.text);
        StringBuilder info = new StringBuilder();
        while (matches.find() && info.length() < 1000) info.append(matches.group().trim()).append('\n');
        if (info.length() > 0)
            return "No recent compositor frame timestamps. Android UI-renderer statistics only (not gameplay FPS):\n" + info.toString().trim();
        return "No usable frame statistics. Open the app, wait for it to render, then sample again. This device or renderer may not expose timing data.";
    }

    static String summarize(String raw, long now) {
        TreeSet<Long> frames = new TreeSet<>();
        for (String line : raw.split("\n")) {
            String[] fields = line.trim().split("\\s+");
            if (fields.length != 3) continue;
            try {
                long t = Long.parseLong(fields[1]);
                if (t > 0 && t < Long.MAX_VALUE && t <= now + 1_000_000_000L) frames.add(t);
            } catch (NumberFormatException ignored) { }
        }
        if (frames.size() < 4 || now - frames.last() > 12_000_000_000L) return null;
        long last = frames.last(), first = 0, previous = 0;
        List<Double> gaps = new ArrayList<>();
        for (long t : frames.tailSet(Math.max(0L, last - 5_000_000_000L))) {
            if (first == 0) first = t;
            if (previous != 0 && t > previous) gaps.add((t - previous) / 1_000_000d);
            previous = t;
        }
        if (gaps.size() < 3 || last <= first) return null;
        double fps = gaps.size() * 1_000_000_000d / (last - first);
        if (!Double.isFinite(fps) || fps > 1000) return null;
        Collections.sort(gaps);
        double median = gaps.get(gaps.size()/2), p95 = gaps.get(Math.min(gaps.size()-1, (int)Math.ceil(gaps.size()*.95)-1));
        return String.format(Locale.US, "%.1f presented FPS\nMedian frame interval: %.2f ms\n95th percentile interval: %.2f ms\n%d intervals over %.2f s\nLast sample, not a live FPS counter.", fps, median, p95, gaps.size(), (last-first)/1e9);
    }

    private static long id(String name) {
        Matcher m = ID.matcher(name);
        try { return m.find() ? Long.parseLong(m.group(1)) : 0; }
        catch (NumberFormatException e) { return 0; }
    }
}
