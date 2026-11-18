package com.vyperia.optimizer;

import java.util.regex.Matcher;
import java.util.regex.Pattern;

final class DisplayOverride {
    static final String DEFAULT = "default";
    private static final Pattern SIZE = Pattern.compile("([0-9]{2,5})x([0-9]{2,5})");

    static String[] read() {
        OptimizerShell.Result result = OptimizerShell.runFor(10, "/system/bin/wm", "size");
        if (result.code != 0) throw new IllegalStateException("Android did not report display resolution.");
        String physical = "", override = DEFAULT;
        for (String line : result.text.split("\n")) {
            line = line.trim();
            if (line.startsWith("Physical size:")) physical = line.substring(14).trim();
            if (line.startsWith("Override size:")) override = line.substring(14).trim();
        }
        if (!valid(physical) || !override.equals(DEFAULT) && !valid(override))
            throw new IllegalStateException("Android reported an unknown resolution format.");
        return new String[]{physical, override};
    }

    static boolean available() {
        try { read(); return true; } catch (RuntimeException e) { return false; }
    }

    static String preset(String physical, int percent) {
        if (!valid(physical) || percent < 50 || percent > 100)
            throw new IllegalArgumentException("Invalid display resolution.");
        if (percent == 100) return DEFAULT;
        String[] parts = physical.split("x");
        int w = Math.max(2, Math.round(Integer.parseInt(parts[0]) * percent / 200f) * 2);
        int h = Math.max(2, Math.round(Integer.parseInt(parts[1]) * percent / 200f) * 2);
        if (Math.min(w, h) < 320) throw new IllegalArgumentException("This size is too small for Android's interface.");
        return w + "x" + h;
    }

    static String write(String value) {
        if (!value.equals(DEFAULT) && !valid(value)) return "Invalid display resolution.";
        String previous = read()[1];
        if (previous.equals(value)) return "";
        OptimizerShell.Result result = OptimizerShell.runFor(10, "/system/bin/wm", "size", value.equals(DEFAULT) ? "reset" : value);
        if (result.code != 0 || result.text.contains("Error") || result.text.contains("Exception"))
            return "Android refused the display resolution: " + result.text.trim();
        try {
            if (read()[1].equals(value)) return "";
            throw new IllegalStateException("Android did not keep the requested display resolution.");
        } catch (RuntimeException e) {
            OptimizerShell.runFor(10, "/system/bin/wm", "size", previous.equals(DEFAULT) ? "reset" : previous);
            return e.getMessage() + " Review Recovery if the display changed.";
        }
    }

    static boolean valid(String value) {
        if (value == null) return false;
        Matcher m = SIZE.matcher(value);
        if (!m.matches()) return false;
        int w = Integer.parseInt(m.group(1)), h = Integer.parseInt(m.group(2));
        return w >= 320 && h >= 320 && w <= 8192 && h <= 8192;
    }
}
