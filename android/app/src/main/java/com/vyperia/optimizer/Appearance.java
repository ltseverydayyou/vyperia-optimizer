package com.vyperia.optimizer;

import android.content.SharedPreferences;
import android.graphics.Color;
import java.util.Locale;

final class Appearance {
    private static final int WHITE = Color.WHITE;
    private static final int BLACK = Color.BLACK;
    private static final String KEY = "theme";
    static final String CUSTOM = "Custom";
    static final Theme[] PRESETS = {
            new Theme("Vyperia", 0xFF100B1A, 0xFFB99BFF),
            new Theme("Black", 0xFF000000, 0xFFE1E6ED),
            new Theme("Blurple", 0xFF101220, 0xFF9096FF),
            new Theme("Midnight Purple", 0xFF100A17, 0xFFD3A6FF),
            new Theme("Ocean", 0xFF06121A, 0xFF6AD5FF),
            new Theme("Forest", 0xFF091611, 0xFF94DEB6),
            new Theme("Rose", 0xFF1B1016, 0xFFFFA5C6),
            new Theme("Light", 0xFFF4F5F7, 0xFF343B48)
    };

    final Theme theme;
    final boolean light;
    final int text, muted, panel, raised, line, accent, accentInk, accentSoft;

    Appearance(Theme theme) {
        this.theme = theme;
        light = Color.luminance(theme.bg) > .32f;
        int ink = light ? BLACK : WHITE;
        panel = mix(theme.bg, ink, light ? .035f : .065f);
        raised = mix(theme.bg, ink, light ? .07f : .115f);
        line = mix(theme.bg, ink, light ? .18f : .19f);
        text = legible(mix(theme.bg, ink, .94f), raised);
        muted = legible(mix(theme.bg, ink, .65f), raised);
        accentSoft = mix(panel, theme.accent, .17f);
        accent = legible(theme.accent, panel);
        accentInk = contrast(theme.accent, BLACK) >= contrast(theme.accent, WHITE) ? BLACK : WHITE;
    }

    static Appearance load(SharedPreferences prefs) {
        String name = prefs.getString(KEY, "");
        if (name.isEmpty()) {
            if (prefs.getBoolean("light", false)) name = "Light";
            else {
                String previous = prefs.getString("accent", "");
                if (previous.equals("Mint")) name = "Forest";
                if (previous.equals("Blue")) name = "Ocean";
                if (previous.equals("Rose")) name = "Rose";
            }
        }
        if (name.equals(CUSTOM))
            return new Appearance(new Theme(CUSTOM, prefs.getInt("theme_bg", PRESETS[0].bg),
                    prefs.getInt("theme_accent", PRESETS[0].accent)));
        for (Theme theme : PRESETS) if (theme.name.equals(name)) return new Appearance(theme);
        return new Appearance(PRESETS[0]);
    }

    static void save(SharedPreferences prefs, Theme theme) {
        SharedPreferences.Editor edit = prefs.edit().putString(KEY, theme.name);
        if (theme.name.equals(CUSTOM))
            edit.putInt("theme_bg", theme.bg).putInt("theme_accent", theme.accent);
        edit.apply();
    }

    static String hex(int color) { return String.format(Locale.ROOT, "#%06X", color & 0xFFFFFF); }

    static int parse(String value) {
        String hex = value.trim().replaceFirst("^#", "");
        if (!hex.matches("[0-9a-fA-F]{6}")) throw new IllegalArgumentException("Enter six hex digits, such as #5865F2.");
        return Color.parseColor("#" + hex);
    }

    static int legible(int ink, int bg) {
        if (contrast(ink, bg) >= 4.5f) return ink;
        int toward = contrast(WHITE, bg) >= contrast(BLACK, bg) ? WHITE : BLACK;
        for (int step = 1; step <= 20; step++) {
            int shade = mix(ink, toward, step / 20f);
            if (contrast(shade, bg) >= 4.5f) return shade;
        }
        return toward;
    }

    private static float contrast(int a, int b) {
        float x = Color.luminance(a) + .05f, y = Color.luminance(b) + .05f;
        return Math.max(x, y) / Math.min(x, y);
    }

    static int mix(int a, int b, float ratio) {
        return Color.rgb(interpolate(Color.red(a), Color.red(b), ratio),
                interpolate(Color.green(a), Color.green(b), ratio), interpolate(Color.blue(a), Color.blue(b), ratio));
    }

    private static int interpolate(int a, int b, float ratio) { return Math.round(a + (b - a) * ratio); }

    static final class Theme {
        final String name;
        final int bg, accent;

        Theme(String name, int bg, int accent) {
            this.name = name;
            this.bg = bg;
            this.accent = accent;
        }
    }
}
