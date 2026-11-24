package com.vyperia.optimizer;

import android.os.Build;
import java.math.BigDecimal;
import java.net.IDN;
import java.util.Arrays;
import java.util.Locale;
import java.util.regex.Pattern;

final class DeviceOptions {
    static final String DNS = "private_dns";
    static final String DISPLAY_SIZE = "display-size";
    static final String FRAME = "frame-stats:";
    static final String RATE = "display_rates";
    static final String DATA_SAVER = "data_saver";
    static final String STAY_AWAKE = "stay_on_while_plugged_in";
    static final String ROTATION = "user_rotation";
    static final String WIFI_LOG = "wifi_verbose_logging";
    static final String ANGLE = "angle:";
    static final String DRIVER = "driver:";
    static final String GAME = "game:";
    static final String COMPAT = "compat-scale:";
    static final String CUSTOM = "game-custom:";
    static final String BACK = "background:";
    static final String METERED = "metered:";
    static final String EXEMPT = "battery-exempt:";
    static final String STANDBY = "standby:";
    static final String REMOVAL = "removed:";
    static final String[] RATE_KEYS = {"min_refresh_rate", "peak_refresh_rate"};
    static final String[] DNS_KEYS = {"private_dns_mode", "private_dns_specifier"};
    static final String[] ANGLE_KEYS = {"angle_gl_driver_selection_pkgs", "angle_gl_driver_selection_values"};
    static final String[] DRIVER_KEYS = {"updatable_driver_production_opt_in_apps",
            "updatable_driver_prerelease_opt_in_apps", "updatable_driver_production_opt_out_apps"};

    static final class Toggle {
        final String id, scope, name, summary;
        final int sdk;
        Toggle(String id, String scope, String name, String summary, int sdk) {
            this.id = id; this.scope = scope; this.name = name; this.summary = summary; this.sdk = sdk;
        }
    }

    static final Toggle[] POWER = {
            g("adaptive_battery_management_enabled", "Adaptive Battery", "Limit battery use by apps you rarely use. Android may delay some background work.", 28),
            g("app_standby_enabled", "App Standby", "Let Android manage background work based on how often you use an app.", 28),
            g("wifi_scan_always_enabled", "Wi-Fi scanning", "Let location services scan nearby Wi-Fi even when Wi-Fi is off.", 26),
            g("ble_scan_always_enabled", "Bluetooth scanning", "Let location services scan nearby Bluetooth even when Bluetooth is off.", 26),
            g("mobile_data_always_on", "Keep mobile data active", "Keep cellular data active while on Wi-Fi for faster switching between networks.", 26),
            g("wifi_wakeup_enabled", "Turn on Wi-Fi automatically", "Allow Android to turn Wi-Fi on near saved networks, if your phone supports it.", 28)
    };
    static final Toggle[] DISPLAY = {
            g("disable_window_blurs", "Disable window blur", "Use plain backgrounds for supported dialogs and panels.", 31),
            s("screen_brightness_mode", "Adaptive brightness", "Automatically adjust brightness using the ambient light sensor.", 26),
            s("accelerometer_rotation", "Auto-rotate", "Let Android rotate the display when you turn your phone.", 26),
            s("haptic_feedback_enabled", "Touch vibration", "Enable vibration for taps and other supported interactions.", 26),
            s("sound_effects_enabled", "Touch sounds", "Play interface sound effects when Android or an app uses them.", 26),
            s("dtmf_tone", "Dial pad tones", "Play a tone when tapping numbers in a compatible phone app.", 26),
            g("heads_up_notifications_enabled", "Pop-up notifications", "Allow compatible Android builds to show heads-up notifications.", 26)
    };
    static final Toggle[] DEVELOPER = {
            s("show_touches", "Show taps", "Draw a marker where you touch the screen.", 26),
            s("pointer_location", "Pointer location", "Draw a trace and display touch coordinates.", 26),
            g("force_resizable_activities", "Force resizable activities", "Allow more apps in split-screen on supported devices. A reboot may be required.", 26),
            g("enable_freeform_support", "Freeform windows", "Allow experimental floating windows where Android and your launcher support them. A reboot may be required.", 26)
    };
    static final Toggle[] NOTIFICATIONS = {
            new Toggle("show_notification_snooze", "secure", "Notification snoozing",
                    "Let supported Android builds offer a snooze action on notifications.", 31)
    };

    private static Toggle g(String id, String name, String desc, int sdk) { return new Toggle(id, "global", name, desc, sdk); }
    private static Toggle s(String id, String name, String desc, int sdk) { return new Toggle(id, "system", name, desc, sdk); }

    static Toggle toggle(String id) {
        for (Toggle option : POWER) if (option.id.equals(id)) return option;
        for (Toggle option : DISPLAY) if (option.id.equals(id)) return option;
        for (Toggle option : DEVELOPER) if (option.id.equals(id)) return option;
        for (Toggle option : NOTIFICATIONS) if (option.id.equals(id)) return option;
        return null;
    }
    static boolean canWriteLocally(String id) {
        return oneOf(id, "screen_off_timeout", "font_scale", "accelerometer_rotation", ROTATION,
                "screen_brightness_mode", "haptic_feedback_enabled", "sound_effects_enabled", "dtmf_tone");
    }

    static boolean localValue(String id, String value) {
        if (!canWriteLocally(id)) return false;
        if (value.equals("null")) return true;
        switch (id) {
            case "screen_off_timeout": return value.matches("[0-9]{1,10}") && Long.parseLong(value) <= Integer.MAX_VALUE;
            case "font_scale": return number(value, .5, 3);
            case ROTATION: return oneOf(value, "0", "1", "2", "3");
            default: return oneOf(value, "0", "1");
        }
    }

    static String scope(String id) {
        if (canWriteLocally(id)) return "system";
        Toggle preset = toggle(id);
        return preset == null ? "global" : preset.scope;
    }

    static boolean developerSetting(String id) {
        if (id.equals(STAY_AWAKE)) return true;
        for (Toggle option : DEVELOPER) if (option.id.equals(id)) return true;
        for (Toggle option : NOTIFICATIONS) if (option.id.equals(id)) return true;
        return false;
    }

    static boolean remote(String id) {
        return developerSetting(id) || id.equals(DISPLAY_SIZE) || id.equals(RATE) || id.equals(DNS) || id.equals(DATA_SAVER) || id.equals(WIFI_LOG) || id.equals("cached_apps_freezer")
                || id.startsWith(ANGLE) || id.startsWith(DRIVER) || id.startsWith(GAME) || id.startsWith(CUSTOM)
                || id.startsWith(COMPAT) || id.startsWith(BACK) || id.startsWith(METERED) || id.startsWith(EXEMPT)
                || id.startsWith(STANDBY) || id.startsWith(REMOVAL);
    }
    static String title(String raw) {
        return raw.substring(0, 1).toUpperCase(Locale.ROOT) + raw.substring(1);
    }
    static String host(String raw) {
        String value = IDN.toASCII(raw.trim(), IDN.USE_STD3_ASCII_RULES).toLowerCase(Locale.ROOT);
        if (value.length() > 253 || !value.contains(".") || value.matches("[0-9.]+")
                || !Pattern.matches("[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)+", value))
            throw new IllegalArgumentException("Enter a DNS provider hostname, for example dns.google.");
        return value;
    }
    static boolean number(String value, double min, double max) {
        if (value == null || !value.matches("[0-9]{1,5}(\\.[0-9]{1,7})?")) return false;
        double n = Double.parseDouble(value);
        return n >= min && n <= max;
    }
    static BigDecimal decimal(String value, String message) {
        String raw = value.trim().replace(',', '.');
        if (!raw.matches("(?:[0-9]{1,10}(?:\\.[0-9]{0,12})?|\\.[0-9]{1,12})"))
            throw new IllegalArgumentException(message);
        return new BigDecimal(raw);
    }
    static String plain(BigDecimal number) { return number.stripTrailingZeros().toPlainString(); }
    static int integer(String value, int min, int max, String message) {
        String raw = value.trim();
        if (!raw.matches("[0-9]{1,10}")) throw new IllegalArgumentException(message);
        long number = Long.parseLong(raw);
        if (number < min || number > max) throw new IllegalArgumentException(message);
        return (int) number;
    }
    static boolean oneOf(String value, String... values) { return Arrays.asList(values).contains(value); }
    static boolean available(Toggle option) { return Build.VERSION.SDK_INT >= option.sdk; }
    static String description(String key, String value) {
        if (key.startsWith(ANGLE)) {
            switch (value) {
                case "angle": return "ANGLE (Vulkan)";
                case "native": return "Native OpenGL ES";
                default: return "Android default";
            }
        }
        if (key.startsWith(DRIVER)) {
            if (value.equals("1,0,0")) return "Vendor driver";
            if (value.equals("0,1,0")) return "Developer driver";
            if (value.equals("0,0,1")) return "System driver";
            if (value.equals("0,0,0")) return "Android default";
            return "Existing driver override";
        }
        if (key.equals(RATE)) {
            String[] limits = value.split(",", -1);
            return limits.length != 2 ? value : hz(limits[0]) + " minimum · " + hz(limits[1]) + " maximum";
        }
        if (key.equals(DNS)) {
            String[] parts = value.split(",", -1);
            if (parts[0].equals("hostname") && parts.length == 2) return parts[1];
            if (parts[0].equals("off")) return "Off";
            return "Automatic";
        }
        if (key.startsWith(BACK)) {
            if (value.equals("ignore") || value.equals("deny")) return "Restricted";
            if (value.equals("foreground")) return "Foreground only";
            return value.equals("allow") ? "Allowed" : "Android default";
        }
        if (key.equals(DATA_SAVER)) return value.equals("1") ? "On" : "Off";
        if (key.startsWith(METERED)) {
            if (value.equals("deny")) return "Restrict metered background data";
            return value.equals("allow") ? "Allow with Data Saver" : "Android default";
        }
        if (key.startsWith(EXEMPT)) return value.equals("system") ? "System exemption" : value.equals("1") ? "Unrestricted" : "Android-managed";
        if (key.equals(DISPLAY_SIZE)) return value.equals(DisplayOverride.DEFAULT) ? "Native display resolution" : value + " px";
        if (key.startsWith(COMPAT)) return CompatScale.describe(value);
        if (key.startsWith(GAME)) return title(value);
        if (key.startsWith(CUSTOM)) {
            if (GameTuning.NONE.equals(value)) return "No custom limits";
            try { return GameTuning.parse(value).summary(); }
            catch (IllegalArgumentException e) { return value; }
        }
        if (key.startsWith(STANDBY)) {
            switch (value) {
                case "10": return "Active";
                case "20": return "Working set";
                case "30": return "Frequent";
                case "40": return "Rare";
                case "45": return "Restricted";
                case "5": return "Exempt";
                case "50": return "Never used";
                default: return value;
            }
        }
        if (key.startsWith(REMOVAL)) return value.equals("removed") ? "Removed from this profile" : "Installed for this profile";
        if (key.equals("low_power_trigger_level")) return value.equals("null") || value.equals("0") ? "Off" : value + "%";
        if (key.equals("font_scale")) return value.equals("null") ? "Android default" : value + "×";
        if (key.equals(ROTATION)) return value.matches("[0-3]") ? Integer.parseInt(value) * 90 + "°" : "Android default";
        if (key.equals(STAY_AWAKE)) return stayAwake(value);
        if (key.equals(WIFI_LOG)) return value.equals("1") ? "On" : "Off";
        if (key.equals("cached_apps_freezer")) return value.equals("null") || value.equals("device_default") ? "Android default" : title(value);
        if (toggle(key) != null) return value.equals("1") ? "On" : value.equals("0") ? "Off" : "Android default";
        return value;
    }
    static String stayAwake(String value) {
        if (!value.matches("[0-9]{1,2}")) return "Android default";
        int mask = Integer.parseInt(value);
        if (mask == 0) return "Off";
        java.util.List<String> sources = new java.util.ArrayList<>();
        String[] names = {"AC", "USB", "Wireless", "Dock"};
        for (int bit = 0; bit < names.length; bit++) if ((mask & (1 << bit)) != 0) sources.add(names[bit]);
        return sources.isEmpty() ? "Android default" : String.join(", ", sources);
    }

    static String hz(String value) { return value.equals("null") || value.equals("0") ? "Default" : value + " Hz"; }
}
