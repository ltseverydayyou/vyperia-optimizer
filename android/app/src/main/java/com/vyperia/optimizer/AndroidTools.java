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
    static final String PROJECT = "https://github.com/ltseverydayyou/vyperia-optimizer";
    static final String RELEASE = PROJECT + "/releases";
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
    private static final Pattern ANDROID_TAG = Pattern.compile("v?([0-9]{1,5}\\.[0-9]{1,5}\\.[0-9]{1,5})(?:-android)?");

    static AndroidRelease selectRelease(JSONArray releases, AndroidRelease best) throws Exception {
        for (int i = 0; i < releases.length(); i++) {
            JSONObject release = releases.getJSONObject(i);
            if (release.optBoolean("draft") || release.optBoolean("prerelease")) continue;
            String tag = release.optString("tag_name", "");
            Matcher match = ANDROID_TAG.matcher(tag);
            if (!match.matches()) continue;
            String version = match.group(1);
            JSONArray assets = release.optJSONArray("assets");
            if (assets == null || best != null && !newer(version, best.version)) continue;
            String download = RELEASE + "/download/" + tag + "/Vyperia-Optimizer.apk";
            for (int j = 0; j < assets.length(); j++) {
                JSONObject asset = assets.getJSONObject(j);
                if ("Vyperia-Optimizer.apk".equals(asset.optString("name")) &&
                    "uploaded".equals(asset.optString("state")) &&
                    download.equals(asset.optString("browser_download_url"))) {
                    best = new AndroidRelease(version, tag, download);
                    break;
                }
            }
        }
        return best;
    }

    static AndroidRelease releaseTag() throws Exception {
        AndroidRelease best = null;
        for (int page = 1; page <= 10; page++) {
            JSONArray releases = readReleases(page);
            best = selectRelease(releases, best);
            if (releases.length() < 20) break;
        }
        return best;
    }

    private static JSONArray readReleases(int page) throws Exception {
        URL url = new URL("https://api.github.com/repos/ltseverydayyou/vyperia-optimizer/releases?per_page=20&page=" + page);
        HttpURLConnection net = (HttpURLConnection) url.openConnection();
        net.setConnectTimeout(8000);
        net.setReadTimeout(8000);
        net.setRequestProperty("Accept", "application/json");
        net.setRequestProperty("User-Agent", "Vyperia-Optimizer-Android");
        try {
            if (net.getResponseCode() != 200) throw new IllegalStateException("GitHub could not return the latest release.");
            try (InputStream stream = net.getInputStream(); ByteArrayOutputStream body = new ByteArrayOutputStream()) {
                byte[] buf = new byte[4096];
                int n;
                while ((n = stream.read(buf)) != -1) {
                    if (body.size() + n > 2 * 1024 * 1024) throw new IllegalStateException("The release response is too large.");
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
