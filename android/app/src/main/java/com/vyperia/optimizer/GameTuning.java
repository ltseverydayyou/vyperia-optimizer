package com.vyperia.optimizer;

import java.math.BigDecimal;

final class GameTuning {
    static final String NONE = "none";
    static final String FULL = "disable";
    static final int MAX_PERCENT = 200;
    final int fps;
    final String scale;

    GameTuning(String fps, String scale) {
        this.fps = DeviceOptions.integer(fps, 0, Integer.MAX_VALUE, "Enter 0 for no cap or a positive whole FPS.");
        this.scale = scale.equals(FULL) ? FULL : factor(Float.parseFloat(scale));
    }

    static GameTuning parse(String value) {
        if (NONE.equals(value)) return new GameTuning("0", FULL);
        String[] parts = value.split(",", -1);
        if (parts.length != 2) throw new IllegalArgumentException("Invalid game settings.");
        return new GameTuning(parts[0], parts[1]);
    }

    static String fromPercent(String input) {
        String message = "Enter a percentage greater than 0 and up to " + MAX_PERCENT + ".";
        BigDecimal percent = DeviceOptions.decimal(input, message);
        if (percent.signum() <= 0 || percent.compareTo(BigDecimal.valueOf(MAX_PERCENT)) > 0)
            throw new IllegalArgumentException(message);
        if (percent.compareTo(BigDecimal.valueOf(100)) == 0) return FULL;
        return factor(percent.movePointLeft(2).floatValue());
    }

    static String fit(int width, int height, int targetW, int targetH) {
        if (width <= 0 || height <= 0) throw new IllegalArgumentException("Android did not report the display size.");
        float scale = Math.min((float) Math.min(targetW, targetH) / Math.min(width, height),
                (float) Math.max(targetW, targetH) / Math.max(width, height));
        if (scale > MAX_PERCENT / 100f) throw new IllegalArgumentException("Target size exceeds " + MAX_PERCENT + "%.");
        return scale == 1 ? FULL : factor(scale);
    }

    static String factor(float value) {
        if (!Float.isFinite(value) || value <= 0) throw new IllegalArgumentException("Render scale must be greater than 0.");
        return DeviceOptions.plain(new BigDecimal(Float.toString(value)));
    }

    String percent() {
        return scale.equals(FULL) ? "100" : DeviceOptions.plain(new BigDecimal(scale).movePointRight(2));
    }

    int pixels(int base) {
        return scale.equals(FULL) ? base : Math.round(base * Float.parseFloat(scale));
    }

    String value() { return fps + "," + scale; }

    String summary() {
        return (scale.equals(FULL) ? "Full resolution" : percent() + "% resolution")
                + " · " + (fps == 0 ? "No FPS cap" : fps + " FPS cap");
    }
}
