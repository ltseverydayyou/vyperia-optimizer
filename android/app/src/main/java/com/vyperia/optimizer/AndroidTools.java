package com.vyperia.optimizer;

import android.net.Uri;
import android.os.Build;
import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.regex.Pattern;
import org.json.JSONArray;
import org.json.JSONObject;

final class AndroidTools {
    static final String PROJECT = "https://gitlab.com/ltseverydayyou/vyperia-optimizer";
    static final String RELEASE = PROJECT + "/-/releases/permalink/latest";
    static final String DOWNLOAD = RELEASE + "/downloads/Vyperia-Optimizer.apk";
    private static final Pattern VERSION = Pattern.compile("[vV]?[0-9]{1,5}\\.[0-9]{1,5}\\.[0-9]{1,5}");
    static final String[] ANIMATIONS = {"window_animation_scale", "transition_animation_scale", "animator_duration_scale"};
    static final String[] ANIMATION_NAMES = {"Window animation", "Transition animation", "Animator duration"};

    static String bytes(long size) {
        if (size < 0) return "Unavailable";
        if (size < 1024) return size + " B";
        for (String unit : new String[]{"KB", "MB", "GB", "TB"}) {
            double count = size / 1024d;
            if (count < 1024d || unit.equals("TB"))
                return String.format(java.util.Locale.getDefault(), count < 10 ? "%.1f %s" : "%.0f %s", count, unit);
            size /= 1024;
        }
        return size + " B";
    }
    static String releaseTag() throws Exception {
        URL url = new URL("https://gitlab.com/api/v4/projects/88913030/releases/permalink/latest");
        HttpURLConnection net = (HttpURLConnection) url.openConnection();
        net.setConnectTimeout(8000);
        net.setReadTimeout(8000);
        net.setRequestProperty("Accept", "application/json");
        net.setRequestProperty("User-Agent", "Vyperia-Optimizer-Android");
        try {
            if (net.getResponseCode() != 200) throw new IllegalStateException("GitLab could not return the latest release.");
            try (InputStream stream = net.getInputStream(); ByteArrayOutputStream body = new ByteArrayOutputStream()) {
                byte[] buf = new byte[4096];
                int n;
                while ((n = stream.read(buf)) != -1) {
                    if (body.size() + n > 262144) throw new IllegalStateException("The release response is too large.");
                    body.write(buf, 0, n);
                }
                JSONObject json = new JSONObject(new String(body.toByteArray(), StandardCharsets.UTF_8));
                JSONArray links = json.getJSONObject("assets").getJSONArray("links");
                boolean apkFound = false;
                for (int i = 0; i < links.length(); i++) {
                    String asset = links.getJSONObject(i).optString("direct_asset_url");
                    if (asset.startsWith(PROJECT + "/-/releases/") && asset.endsWith("/downloads/Vyperia-Optimizer.apk")) {
                        apkFound = true;
                        break;
                    }
                }
                if (!apkFound) return null;
                String tag = json.getString("tag_name");
                if (!VERSION.matcher(tag).matches()) throw new IllegalStateException("GitLab returned an unsupported version tag.");
                return tag.matches("^[vV].*") ? tag.substring(1) : tag;
            }
        } finally { net.disconnect(); }
    }
    static boolean newer(String released, String installed) {
        String[] a = released.split("\\."), b = installed.split("\\.");
        for (int i = 0; i < 3; i++) {
            int x = Integer.parseInt(a[i]), y = Integer.parseInt(b[i]);
            if (x != y) return x > y;
        }
        return false;
    }
    static Uri packageUri(String pkg) { return Uri.fromParts("package", pkg, null); }
    static String device() { return Build.MANUFACTURER + " " + Build.MODEL; }
}
