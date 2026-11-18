package com.vyperia.optimizer;

import android.net.Uri;
import android.os.Build;
import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.regex.Pattern;
import java.util.regex.Matcher;
import org.json.JSONArray;
import org.json.JSONObject;

final class AndroidTools {
    static final String PROJECT = "https://gitlab.com/ltseverydayyou/vyperia-optimizer";
    static final String RELEASE = PROJECT + "/-/releases/permalink/latest";
    static final String DOWNLOAD = RELEASE + "/downloads/Vyperia-Optimizer.apk";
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
    static final class AndroidRelease {
        final String version, tag, download;
        AndroidRelease(String version, String tag, String download) {
            this.version = version; this.tag = tag; this.download = download;
        }
    }
    private static final Pattern APK = Pattern.compile(
            "^https://gitlab\\.com/api/v4/projects/88913030/packages/generic/vyperia-optimizer-android/([0-9]{1,5}\\.[0-9]{1,5}\\.[0-9]{1,5})(?:-r[0-9]+(?:-[a-zA-Z0-9]+)?)?/Vyperia-Optimizer\\.apk$");

    static AndroidRelease releaseTag() throws Exception {
        AndroidRelease best = null;
        for (int page = 1; page <= 10; page++) {
            JSONArray releases = readReleases(page);
            for (int i = 0; i < releases.length(); i++) {
                JSONObject release = releases.getJSONObject(i);
                JSONArray links = release.getJSONObject("assets").getJSONArray("links");
                for (int j = 0; j < links.length(); j++) {
                    JSONObject link = links.getJSONObject(j);
                    Matcher match = APK.matcher(link.optString("url"));
                    if (!"Vyperia-Optimizer.apk".equals(link.optString("name")) || !match.matches()) continue;
                    String version = match.group(1);
                    String tag = release.getString("tag_name");
                    String download = link.optString("direct_asset_url");
                    if (!download.startsWith(PROJECT + "/-/releases/") ||
                            !download.endsWith("/downloads/Vyperia-Optimizer.apk")) continue;
                    if (best == null || newer(version, best.version))
                        best = new AndroidRelease(version, tag, download);
                }
            }
            if (releases.length() < 20) break;
        }
        return best;
    }
    private static JSONArray readReleases(int page) throws Exception {
        URL url = new URL("https://gitlab.com/api/v4/projects/88913030/releases?per_page=20&page=" + page);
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
                return new JSONArray(new String(body.toByteArray(), StandardCharsets.UTF_8));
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
