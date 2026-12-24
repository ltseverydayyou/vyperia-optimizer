package com.vyperia.optimizer;

import java.util.Locale;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Parsers for actual Android kernel and framework telemetry, not inferred "boost percentages". */
final class PerformanceDiagnostics {
    static String field(String raw, String pattern) {
        Matcher m = Pattern.compile(pattern, Pattern.MULTILINE).matcher(raw);
        return m.find() ? m.group(1).trim() : "";
    }

    private static String mib(long kib) { return String.format(Locale.ROOT, "%.1f MiB", kib / 1024.0); }

    static long pss(String raw) {
        if (raw.contains("No process found")) return 0;
        Matcher groups = Pattern.compile("TOTAL PSS:\\s*([0-9]+)").matcher(raw);
        long total = 0;
        boolean found = false;
        while (groups.find()) { total += Long.parseLong(groups.group(1)); found = true; }
        return found ? total : -1;
    }

    static String appMemory(String raw) {
        if (raw.contains("No process found")) return "No running process reported.";
        long total = pss(raw);
        if (total < 0) return "Android did not report process memory.";
        return "Reported PSS: " + mib(total) + "\n" + metrics(raw, "TOTAL RSS:", "RSS") +
                metrics(raw, "TOTAL SWAP PSS:", "Swap PSS") +
                "\nPSS includes a proportional share of shared pages; it is not guaranteed reclaimable RAM.";
    }

    private static String metrics(String raw, String key, String label) {
        Matcher m = Pattern.compile(Pattern.quote(key) + "\\s*([0-9]+)").matcher(raw);
        long total = 0;
        boolean found = false;
        while (m.find()) { total += Long.parseLong(m.group(1)); found = true; }
        return found ? label + ": " + mib(total) + "\n" : "";
    }

    static String dexopt(String raw) {
        Matcher m = Pattern.compile("\\[status=([^\\]]+)\\]\\s*\\[reason=([^\\]]+)\\]").matcher(raw);
        java.util.LinkedHashSet<String> rows = new java.util.LinkedHashSet<>();
        while (m.find()) rows.add(m.group(1) + " \u00B7 " + m.group(2));
        if (rows.isEmpty()) return "Android did not report compiled-code status.";
        return String.join("\n", rows) + "\n\nspeed-profile compiles frequently executed code; speed may consume more storage.";
    }

    static String memory(String raw, String psi) {
        String available = field(raw, "^MemAvailable:\\s*(\\d+)");
        String total = field(raw, "^MemTotal:\\s*(\\d+)");
        String swapTotal = field(raw, "^SwapTotal:\\s*(\\d+)");
        String swapFree = field(raw, "^SwapFree:\\s*(\\d+)");
        StringBuilder out = new StringBuilder();
        if (!available.isEmpty() && !total.isEmpty())
            out.append("Available RAM: ").append(mib(Long.parseLong(available))).append(" / ").append(mib(Long.parseLong(total)));
        if (!swapTotal.isEmpty() && !swapFree.isEmpty())
            out.append("\nSwap used: ").append(mib(Long.parseLong(swapTotal) - Long.parseLong(swapFree)));
        String some = field(psi, "^some avg10=([0-9.]+)");
        String full = field(psi, "^full avg10=([0-9.]+)");
        if (!some.isEmpty()) out.append("\nMemory stall (10 s): ").append(some).append("%");
        if (!full.isEmpty()) out.append("\nAll tasks stalled (10 s): ").append(full).append("%");
        if (out.length() == 0) return "Memory pressure unavailable.";
        return out.append("\n\nLow free RAM alone is normal on Android; recurring memory stalls are a stronger sign of pressure.").toString();
    }

    static String wifi(String raw) {
        String rssi = field(raw, "RSSI:\\s*(-?\\d+)");
        if (rssi.isEmpty()) return "Android did not report a connected Wi-Fi radio.";
        StringBuilder out = new StringBuilder("Signal: ").append(rssi).append(" dBm");
        String tx = field(raw, "(?:^|[, ])Tx Link speed:\\s*(\\d+)");
        String rx = field(raw, "(?:^|[, ])Rx Link speed:\\s*(\\d+)");
        if (!tx.isEmpty() && !rx.isEmpty()) out.append("\nLink TX/RX: ").append(tx).append(" / ").append(rx).append(" Mbps");
        String freq = field(raw, "Frequency:\\s*(\\d+)MHz");
        if (!freq.isEmpty()) out.append("\nFrequency: ").append(freq).append(" MHz");
        String retries = field(raw, "^retriedTxPacketsPerSecond:\\s*([0-9.]+)");
        String success = field(raw, "^successfulTxPacketsPerSecond:\\s*([0-9.]+)");
        if (!retries.isEmpty() && !success.isEmpty()) {
            double r = Double.parseDouble(retries), s = Double.parseDouble(success);
            if (r + s > 0) out.append(String.format(Locale.ROOT, "\nTX retry share: %.1f%% (sample)", r / (r + s) * 100));
        }
        return out.append("\n\nRadio link rates are not internet download speeds. Weak signal and retries can limit real throughput.").toString();
    }

    static String thermal(String raw) {
        String status = field(raw, "^Thermal Status:\\s*(\\d+)");
        if (status.isEmpty()) return "Android thermal status unavailable.";
        String[] names = {"None", "Light", "Moderate", "Severe", "Critical", "Emergency", "Shutdown"};
        int n = Integer.parseInt(status);
        StringBuilder out = new StringBuilder("Thermal pressure: ").append(n < names.length ? names[n] : status);
        Matcher m = Pattern.compile("Temperature\\{mValue=([-0-9.]+), mType=([01234]), mName=([^,}]+),").matcher(raw);
        int count = 0;
        while (m.find() && count < 12) {
            double value = Double.parseDouble(m.group(1));
            if (value < -30 || value > 150) continue;
            out.append(String.format(Locale.ROOT, "\n%s: %.1f \u00B0C", m.group(3), value));
            count++;
        }
        return out.append("\n\nThermal limits remain enabled. Higher clock settings cannot eliminate heat throttling.").toString();
    }
}
