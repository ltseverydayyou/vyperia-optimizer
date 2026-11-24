package com.vyperia.optimizer;

import android.app.DownloadManager;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.database.Cursor;
import android.net.Uri;
import android.os.Build;
import android.os.Environment;
import android.widget.LinearLayout;
import android.widget.TextView;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import org.json.JSONArray;
import org.json.JSONObject;

final class ShizukuDownloads {
    static final String RELEASES = "https://github.com/RikkaApps/Shizuku/releases/latest";
    private static final String API = "https://api.github.com/repos/RikkaApps/Shizuku/releases/latest";
    private static final String ASSETS = "https://github.com/RikkaApps/Shizuku/releases/download/";
    private static final long CHECK_INTERVAL = TimeUnit.HOURS.toMillis(8);
    private static final long DOWNLOAD_INTERVAL = TimeUnit.MINUTES.toMillis(10);
    private static final long RETRY_INTERVAL = TimeUnit.MINUTES.toMillis(10);
    private static final Pattern VERSION = Pattern.compile("v?([0-9]{1,4}\\.[0-9]{1,4}\\.[0-9]{1,4})");
    private static final Pattern APK = Pattern.compile("(?i)shizuku[-._a-z0-9]{0,110}\\.apk");
    private static final Pattern BUILD = Pattern.compile("\\.r([0-9]{1,8})(?:[.-]|$)");
    private final MainActivity ui;
    private final SharedPreferences prefs;
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private Release release;
    private long checked, tried;
    private boolean checking, queued, failed, closed;
    private TextView summary;

    ShizukuDownloads(MainActivity ui) {
        this.ui = ui;
        prefs = ui.getSharedPreferences("shizuku-release", 0);
        try {
            release = release(prefs.getString("tag", ""), prefs.getString("apk", ""));
            checked = prefs.getLong("checked", 0);
        } catch (IllegalArgumentException ignored) { }
    }

    void detach() { summary = null; }

    void close() {
        closed = true;
        detach();
        worker.shutdownNow();
    }

    void resume() {
        long now = System.currentTimeMillis();
        if (!fresh(now, checked, CHECK_INTERVAL) && !fresh(now, tried, RETRY_INTERVAL)) check();
        updateView();
    }

    void show(LinearLayout card, boolean shortcuts) {
        ui.gap(card, 8);
        summary = ui.text("", 12, ui.muted, false);
        ui.push(card, summary);
        updateView();
        ui.gap(card, 11);
        ui.buttons(card, installed() == null ? "Download Shizuku" : "Get latest Shizuku", this::download,
                shortcuts ? "Open Shizuku" : "Check now", shortcuts ? ui::openShizuku : this::check);
        if (shortcuts) return;
        ui.gap(card, 8);
        ui.buttons(card, "Official releases", () -> ui.url(RELEASES), "Downloads",
                () -> ui.open(new Intent(DownloadManager.ACTION_VIEW_DOWNLOADS), null));
    }

    private PackageInfo installed() {
        try { return ui.getPackageManager().getPackageInfo(ShizukuAccess.PKG, 0); }
        catch (PackageManager.NameNotFoundException e) { return null; }
    }

    private void updateView() {
        if (summary == null) return;
        PackageInfo installed = installed();
        String first = installed == null ? "Shizuku isn’t installed" : "Installed " + installed.versionName;
        String second;
        if (checking) second = "Checking official releases…";
        else if (release != null) {
            second = (failed ? "Last checked " : "Official ") + release.tag;
            if (!failed && installed != null && release.isNewer(installed)) second += " available";
        } else second = failed ? "Couldn’t reach GitHub" : "Latest release hasn’t been checked";
        summary.setText(first + "\n" + second);
    }

    private void download() {
        if (release != null && !failed && fresh(System.currentTimeMillis(), checked, DOWNLOAD_INTERVAL)) {
            enqueue(release);
            return;
        }
        queued = true;
        check();
    }

    private void check() {
        if (checking || closed) return;
        checking = true;
        tried = System.currentTimeMillis();
        updateView();
        worker.execute(() -> {
            Release result;
            try { result = fetch(); }
            catch (Exception e) { result = null; }
            Release fetched = result;
            ui.runOnUiThread(() -> finish(fetched));
        });
    }

    private void finish(Release latest) {
        if (closed) return;
        boolean wanted = queued;
        checking = false;
        queued = false;
        failed = latest == null;
        if (latest != null) {
            release = latest;
            checked = System.currentTimeMillis();
            prefs.edit().putString("tag", latest.tag).putString("apk", latest.url).putLong("checked", checked).apply();
        }
        updateView();
        if (!wanted) return;
        if (latest != null) enqueue(latest);
        else ui.confirm("Couldn’t check Shizuku", "Open the official releases page to get the APK.",
                "Open releases", () -> ui.url(RELEASES));
    }

    private void enqueue(Release latest) {
        try {
            DownloadManager manager = ui.getSystemService(DownloadManager.class);
            long previous = prefs.getLong("download", -1);
            if (previous >= 0 && latest.url.equals(prefs.getString("download_url", ""))) {
                try (Cursor rows = manager.query(new DownloadManager.Query().setFilterById(previous))) {
                    if (rows != null && rows.moveToFirst()) {
                        int status = rows.getInt(rows.getColumnIndexOrThrow(DownloadManager.COLUMN_STATUS));
                        if (status == DownloadManager.STATUS_SUCCESSFUL) {
                            ui.open(new Intent(DownloadManager.ACTION_VIEW_DOWNLOADS), null);
                            return;
                        }
                        if (status != DownloadManager.STATUS_FAILED) {
                            ui.announce("Shizuku is already downloading.");
                            return;
                        }
                    }
                }
            }
            DownloadManager.Request request = new DownloadManager.Request(Uri.parse(latest.url))
                    .setTitle("Shizuku " + latest.tag)
                    .setMimeType("application/vnd.android.package-archive")
                    .setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE_NOTIFY_COMPLETED);
            String name = "Vyperia-" + latest.file;
            if (Build.VERSION.SDK_INT >= 29)
                request.setDestinationInExternalPublicDir(Environment.DIRECTORY_DOWNLOADS, name);
            else request.setDestinationInExternalFilesDir(ui, Environment.DIRECTORY_DOWNLOADS, name);
            long id = manager.enqueue(request);
            prefs.edit().putLong("download", id).putString("download_url", latest.url).apply();
            ui.announce("Downloading Shizuku " + latest.tag + "…");
        } catch (RuntimeException e) {
            ui.confirm("Couldn’t start the download", "You can download the APK from Shizuku’s official releases.",
                    "Open releases", () -> ui.url(RELEASES));
        }
    }

    private static boolean fresh(long now, long then, long age) { return now >= then && now - then < age; }

    private static Release fetch() throws Exception {
        HttpURLConnection net = (HttpURLConnection) new URL(API).openConnection();
        net.setConnectTimeout(7000);
        net.setReadTimeout(7000);
        net.setInstanceFollowRedirects(false);
        net.setRequestProperty("Accept", "application/vnd.github+json");
        net.setRequestProperty("User-Agent", "Vyperia-Optimizer-Android");
        try {
            if (net.getResponseCode() != HttpURLConnection.HTTP_OK) throw new IOException("GitHub did not return a release.");
            try (InputStream stream = net.getInputStream(); ByteArrayOutputStream body = new ByteArrayOutputStream()) {
                byte[] buffer = new byte[4096];
                int count;
                while ((count = stream.read(buffer)) != -1) {
                    if (body.size() + count > 262144) throw new IOException("The release response is too large.");
                    body.write(buffer, 0, count);
                }
                return parse(new JSONObject(new String(body.toByteArray(), StandardCharsets.UTF_8)));
            }
        } finally { net.disconnect(); }
    }

    private static Release parse(JSONObject row) throws Exception {
        if (row.optBoolean("draft") || row.optBoolean("prerelease")) throw new IOException("No stable Shizuku release.");
        String tag = row.getString("tag_name");
        JSONArray assets = row.getJSONArray("assets");
        Release result = null;
        for (int i = 0; i < assets.length(); i++) {
            JSONObject asset = assets.getJSONObject(i);
            String name = asset.optString("name");
            if (!APK.matcher(name).matches() || !asset.optString("state").equals("uploaded")) continue;
            Release candidate = release(tag, asset.getString("browser_download_url"));
            if (!candidate.file.equals(name)) continue;
            if (result == null || name.contains("-release.apk")) result = candidate;
        }
        if (result == null) throw new IOException("No Shizuku APK in the latest release.");
        return result;
    }

    private static Release release(String tag, String url) {
        if (!VERSION.matcher(tag).matches() || !url.startsWith(ASSETS + tag + "/"))
            throw new IllegalArgumentException("Invalid official release.");
        String file = url.substring((ASSETS + tag + "/").length());
        if (!APK.matcher(file).matches()) throw new IllegalArgumentException("Invalid APK name.");
        return new Release(tag, url, file);
    }

    private static final class Release {
        final String tag, url, file;
        Release(String tag, String url, String file) {
            this.tag = tag;
            this.url = url;
            this.file = file;
        }

        boolean isNewer(PackageInfo info) {
            Matcher installed = VERSION.matcher(info.versionName == null ? "" : info.versionName);
            Matcher latest = VERSION.matcher(tag);
            if (!installed.lookingAt() || !latest.matches()) return false;
            String current = installed.group(1), released = latest.group(1);
            if (AndroidTools.newer(released, current)) return true;
            if (AndroidTools.newer(current, released)) return false;
            Matcher build = BUILD.matcher(file);
            return build.find() && Long.parseLong(build.group(1)) >
                    (Build.VERSION.SDK_INT >= 28 ? info.getLongVersionCode() : info.versionCode);
        }
    }
}
