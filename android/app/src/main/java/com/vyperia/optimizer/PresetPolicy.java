package com.vyperia.optimizer;

/** Pure preset choice rules, limited to rates actually reported by the display. */
final class PresetPolicy {
    static boolean knownToggle(String value) { return "0".equals(value) || "1".equals(value); }
    static int lowRate(int[] supported) {
        if (supported.length == 0) throw new IllegalArgumentException("No display refresh rates");
        int low = supported[0];
        for (int hz : supported) {
            if (hz == 60) return 60;
            low = Math.min(low, hz);
        }
        return low;
    }
    static int highRate(int[] supported) {
        if (supported.length == 0) throw new IllegalArgumentException("No display refresh rates");
        int high = supported[0];
        for (int hz : supported) high = Math.max(high, hz);
        return high;
    }
}
