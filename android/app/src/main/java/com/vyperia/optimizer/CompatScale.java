package com.vyperia.optimizer;

import java.util.regex.Matcher;
import java.util.regex.Pattern;

final class CompatScale {
    private static final String[] FLAGS = {"DOWNSCALED", "DOWNSCALED_INVERSE",
            "DOWNSCALE_30", "DOWNSCALE_35", "DOWNSCALE_40", "DOWNSCALE_45",
            "DOWNSCALE_50", "DOWNSCALE_55", "DOWNSCALE_60", "DOWNSCALE_65",
            "DOWNSCALE_70", "DOWNSCALE_75", "DOWNSCALE_80", "DOWNSCALE_85", "DOWNSCALE_90"};

    static boolean available() {
        OptimizerShell.Result r = OptimizerShell.runFor(8, "/system/bin/sh", "-c",
                "dumpsys platform_compat | grep -E 'name=DOWNSCALED;|name=DOWNSCALE_50;'");
        return r.code == 0 && r.text.contains("name=DOWNSCALED;") && r.text.contains("name=DOWNSCALE_50;");
    }

    static String read(String pkg) {
        if (!PackageRules.valid(pkg)) throw new IllegalArgumentException("Invalid package.");
        OptimizerShell.Result r = OptimizerShell.runFor(10, "/system/bin/sh", "-c",
                "dumpsys platform_compat | grep -E 'name=DOWNSCALE(D(_INVERSE)?|_[0-9]+);'");
        if (r.code != 0) throw new IllegalStateException("Android does not expose compatibility scaling.");
        StringBuilder result = new StringBuilder();
        for (String flag : FLAGS) {
            String line = null;
            for (String row : r.text.split("\n")) if (row.contains("name=" + flag + ";")) { line = row; break; }
            if (line == null) { result.append('x'); continue; }
            if (!line.contains("disabled")) throw new IllegalStateException("Android uses a different default for " + flag + ".");
            String field = line.contains("rawOverrides=") ? "rawOverrides" : "packageOverrides";
            int start = line.indexOf(field + "={");
            if (start < 0) { result.append('-'); continue; }
            int open = start + field.length() + 1;
            int end = open, depth = 0;
            for (; end < line.length(); end++) {
                char ch = line.charAt(end);
                if (ch == '{') depth++;
                else if (ch == '}' && --depth == 0) break;
            }
            if (end >= line.length() || depth != 0) throw new IllegalStateException("Could not read compatibility overrides.");
            String values = line.substring(open + 1, end);
            Matcher match = Pattern.compile("(?:^|,\\s*)" + Pattern.quote(pkg) + "=([^,}]+)").matcher(values);
            if (!match.find()) { result.append('-'); continue; }
            String val = match.group(1).trim();
            if (!val.equals("true") && !val.equals("false"))
                throw new IllegalStateException("This app has a version-specific compatibility override. Vyperia will not replace it.");
            result.append(val.equals("true") ? '1' : '0');
        }
        if (result.charAt(0) == 'x') throw new IllegalStateException("Android does not expose the downscaling gate.");
        return result.toString();
    }

    static boolean valid(String value) { return value != null && value.length() == FLAGS.length && value.matches("[x01-]+"); }

    static String target(String current, int percent) {
        if (!valid(current) || (percent != 100 && (percent < 30 || percent > 90 || percent % 5 != 0)))
            throw new IllegalArgumentException("Choose a supported resolution preset.");
        char[] next = current.toCharArray();
        for (int i = 0; i < next.length; i++) if (next[i] != 'x') next[i] = '-';
        if (percent != 100) {
            int index = 2 + (percent - 30) / 5;
            if (next[index] == 'x') throw new IllegalArgumentException("This Android build does not support that preset.");
            next[0] = '1';
            next[index] = '1';
        }
        return new String(next);
    }

    static String describe(String value) {
        if (!valid(value)) return value;
        if (value.charAt(1) == '1') return "Existing inverse scaling override";
        if (value.charAt(0) != '1') return "Full resolution / Android default";
        for (int i = FLAGS.length - 1; i >= 2; i--) if (value.charAt(i) == '1') return (30 + (i - 2) * 5) + "% resolution";
        return "Existing compatibility override";
    }

    static synchronized String write(String pkg, String value) {
        if (!valid(value)) return "Invalid resolution override.";
        String before = read(pkg);
        for (int i = 0; i < FLAGS.length; i++)
            if ((before.charAt(i) == 'x') != (value.charAt(i) == 'x')) return "Available compatibility changes changed. Refresh.";
        try {
            change(pkg, before, value);
            if (!read(pkg).equals(value)) throw new IllegalStateException("Android did not retain the requested overrides.");
            return "";
        } catch (RuntimeException e) {
            try {
                change(pkg, read(pkg), before);
                if (!read(pkg).equals(before)) throw new IllegalStateException("Rollback verification failed.");
            } catch (RuntimeException undo) { return e.getMessage() + " Original overrides could not be restored; check Recovery."; }
            return e.getMessage() + " Original overrides restored.";
        }
    }

    private static void change(String pkg, String before, String after) {
        for (int i = FLAGS.length - 1; i >= 0; i--) {
            char to = after.charAt(i);
            if (to == before.charAt(i) || to == 'x') continue;
            OptimizerShell.Result result = to == '-'
                    ? OptimizerShell.runFor(10, "/system/bin/am", "compat", "reset", FLAGS[i], pkg)
                    : OptimizerShell.runFor(10, "/system/bin/am", "compat", to == '1' ? "enable" : "disable", "--no-kill", FLAGS[i], pkg);
            if (result.code != 0 || result.text.contains("Exception") || result.text.contains("Error"))
                throw new IllegalStateException("Android refused " + FLAGS[i] + ": " + result.text.trim());
        }
    }
}
