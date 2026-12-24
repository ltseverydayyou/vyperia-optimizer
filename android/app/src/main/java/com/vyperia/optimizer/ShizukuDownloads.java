package com.vyperia.optimizer;

import android.app.DownloadManager;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.content.pm.Signature;
import android.database.Cursor;
import android.net.Uri;
import android.os.Build;
import android.os.Environment;
import android.os.Handler;
import android.os.Looper;
import android.view.View;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.TextView;
import android.content.res.ColorStateList;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import org.json.JSONArray;
import org.json.JSONObject;

final class ShizukuDownloads {
    enum Source {
        MOD("thedjchi (recommended)", "thedjchi/Shizuku",
                "947e81ed49d6cde4006bd64b94ab69e63f50074ce01451d1bf30acb14e591f37"),
        ORIGINAL("RikkaApps (official)", "RikkaApps/Shizuku",
                "268b5590e868fb08bae7e0ac413564cd1ff88f5ccff74af9dbd0dc918e30db30");
        final String label, repo, fingerprint;
        Source(String label, String repo, String fingerprint) {
            this.label=label; this.repo=repo; this.fingerprint=fingerprint;
        }
        String page() { return "https://github.com/" + repo + "/releases/latest"; }
        String api() { return "https://api.github.com/repos/" + repo + "/releases/latest"; }
        String assets() { return "https://github.com/" + repo + "/releases/download/"; }
        static Source from(String value) {
            try { return valueOf(value); } catch (IllegalArgumentException | NullPointerException e) { return MOD; }
        }
    }
    private static final long CHECK_INTERVAL = TimeUnit.HOURS.toMillis(8);
    private static final long DOWNLOAD_INTERVAL = TimeUnit.MINUTES.toMillis(10);
    private static final long RETRY_INTERVAL = TimeUnit.MINUTES.toMillis(10);
    private static final long MAX_SIZE = 64L * 1024 * 1024;
    private static final Pattern VERSION = Pattern.compile("v?([0-9]{1,4}\\.[0-9]{1,4}\\.[0-9]{1,4})(?:[-.][A-Za-z0-9.-]{1,48})?");
    private static final Pattern APK = Pattern.compile("(?i)shizuku[-._a-z0-9]{0,110}\\.apk");
    private static final Pattern SHA = Pattern.compile("[a-f0-9]{64}");
    private final MainActivity ui;
    private final SharedPreferences prefs;
    private final DownloadManager manager;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final Runnable ticker = this::poll;
    private Source source;
    private Release release;
    private long checked, tried, downloadId, validatedId = -1, validatingId = -1;
    private boolean checking, queued, failed, closed, active;
    private long generation;
    private String validationError;
    private DownloadState download = DownloadState.none();
    private TextView summary, action, cancel, sourceButton, details;
    private ProgressBar progress;

    ShizukuDownloads(MainActivity ui) {
        this.ui = ui;
        prefs = ui.getSharedPreferences("shizuku-release", 0);
        manager = ui.getSystemService(DownloadManager.class);
        source = Source.from(prefs.getString("source", "MOD"));
        downloadId = prefs.getLong("tracked_v2", -1);
        loadCache();
    }
    private void loadCache() {
        checked = prefs.getLong(source.name() + "_checked", 0);
        tried = 0;
        failed = false;
        release = null;
        try {
            release = release(source, prefs.getString(source.name()+"_tag", ""),
                    prefs.getString(source.name()+"_url", ""), prefs.getLong(source.name()+"_size", -1),
                    prefs.getString(source.name()+"_sha", ""));
        } catch (IllegalArgumentException ignored) {}
    }
    void detach() {
        main.removeCallbacks(ticker);
        summary=null; action=null; cancel=null; sourceButton=null; details=null; progress=null;
    }
    void close() {
        closed=true;
        pause();
        detach();
        worker.shutdownNow();
    }
    void pause() {
        active=false;
        main.removeCallbacks(ticker);
    }
    void resume() {
        active=true;
        long now=System.currentTimeMillis();
        if (!fresh(now,checked,CHECK_INTERVAL) && !fresh(now,tried,RETRY_INTERVAL)) check();
        poll();
    }

    void show(LinearLayout card, boolean shortcuts) {
        ui.gap(card,8);
        summary=ui.text("",12,ui.muted,false);
        ui.push(card,summary);
        ui.gap(card,9);
        sourceButton=ui.button("Release source",false,this::chooseSource);
        ui.push(card,sourceButton);
        ui.gap(card,9);
        details=ui.text("",12,ui.muted,true);
        details.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_NONE);
        ui.push(card,details);
        progress=new ProgressBar(ui,null,android.R.attr.progressBarStyleHorizontal);
        progress.setMax(1000);
        progress.setProgressTintList(ColorStateList.valueOf(ui.accentColor()));
        progress.setIndeterminateTintList(ColorStateList.valueOf(ui.accentColor()));
        progress.setProgressBackgroundTintList(ColorStateList.valueOf(0x337F7F7F));
        progress.setContentDescription("Shizuku download progress");
        ui.push(card,progress);
        cancel=ui.button("Cancel download",false,this::cancel);
        ui.push(card,cancel);
        action=ui.button("Download Shizuku",true,this::action);
        ui.push(card,action);
        ui.gap(card,7);
        ui.buttons(card, shortcuts ? "Open Shizuku" : "Check latest", shortcuts ? ui::openShizuku : this::check,
                "Release page", () -> ui.url(source.page()));
        if (!shortcuts) {
            ui.gap(card,7);
            ui.push(card,ui.button("Downloads",false,this::openDownloads));
        }
        poll();
    }

    private PackageInfo installed() {
        try {
            return ui.getPackageManager().getPackageInfo(ShizukuAccess.PKG, signatureFlags());
        } catch (PackageManager.NameNotFoundException e) { return null; }
    }
    private static int signatureFlags() {
        return Build.VERSION.SDK_INT >= 28 ? PackageManager.GET_SIGNING_CERTIFICATES : PackageManager.GET_SIGNATURES;
    }
    private static String installedSigner(PackageInfo info) {
        if (info == null) return "";
        try {
            Signature[] signatures = Build.VERSION.SDK_INT >= 28 ?
                    (info.signingInfo == null ? null : info.signingInfo.getApkContentsSigners()) : info.signatures;
            if (signatures == null || signatures.length != 1) return "";
            return hex(MessageDigest.getInstance("SHA-256").digest(signatures[0].toByteArray()));
        } catch (Exception e) { return ""; }
    }
    private static String provider(PackageInfo pkg) {
        String signer=installedSigner(pkg);
        for (Source s : Source.values()) if (s.fingerprint.equals(signer)) return s.label;
        return "Unknown signer";
    }
    private boolean mismatch(Source desired) {
        PackageInfo info=installed();
        return info!=null && !desired.fingerprint.equals(installedSigner(info));
    }
    private void chooseSource() {
        if (checking && queued || download.running() || validatingId >= 0) {
            ui.announce("Cancel or finish the current download before switching source.");
            return;
        }
        Source[] choices=Source.values();
        String[] names=new String[choices.length];
        for (int i=0;i<choices.length;i++) names[i]=choices[i].label+(source==choices[i]?"  (selected)":"");
        ui.singles("Shizuku release source",names,value -> {
            for (int i=0;i<choices.length;i++) if (names[i].equals(value)) selectSource(choices[i]);
        });
    }
    private void selectSource(Source next) {
        if (source==next) return;
        source=next;
        generation++;
        checking=false; queued=false;
        resetTracked(false);
        prefs.edit().putString("source",source.name()).apply();
        loadCache();
        poll();
        check();
    }
    private void updateView() {
        if (summary == null) return;
        PackageInfo installed=installed();
        String first=installed==null?"Shizuku is not installed":"Installed "+installed.versionName+" ("+provider(installed)+")";
        String second=checking?"Checking "+source.label+" releases...":
                release!=null?(failed?"Saved release ":"Latest ")+release.tag:
                        failed?"Could not reach this release source":"Latest release not checked";
        if (mismatch(source)) second+="\nDifferent signing key: Android will not update this installed copy in place.";
        summary.setText(first+"\n"+second);
        sourceButton.setText(source.label+"  |  Change source");
        boolean busyDownload=download.running() || validatingId>=0;
        boolean inProgress=busyDownload || (checking && queued);
        sourceButton.setEnabled(!inProgress);
        progress.setVisibility(inProgress || download.success()?View.VISIBLE:View.GONE);
        progress.setIndeterminate(inProgress && (download.total<=0 || validatingId>=0 || checking));
        if (download.total>0 && !progress.isIndeterminate()) {
            double ratio=Math.max(0, Math.min(1, (double)download.bytes/download.total));
            progress.setProgress((int)Math.round(ratio*1000), false);
        } else if (download.success()) {
            progress.setIndeterminate(false); progress.setProgress(1000,false);
        }
        String label="";
        if (checking && queued) label="Resolving latest APK...";
        else if (validatingId>=0) label="Checking package, signature and file integrity...";
        else if (download.running()) {
            label=download.label()+"  "+AndroidTools.bytes(Math.max(0,download.bytes));
            long total=download.total;
            if (total>0) label+=" / "+AndroidTools.bytes(total)+"  ("+Math.min(100,Math.max(0,download.bytes*100/total))+"%)";
            else label+=" downloaded";
        } else if (download.success()) {
            label=validationError!=null?"Validation failed: "+validationError:
                    validatedId==downloadId?"APK verified. Ready to review.":"Download complete.";
        } else if (validationError!=null) label="Validation failed: "+validationError;
        else if (download.status==DownloadManager.STATUS_FAILED) label="Download failed ("+download.reason+"). Retry or choose another release source.";
        details.setText(label);
        details.setVisibility(label.isEmpty()?View.GONE:View.VISIBLE);
        cancel.setVisibility(inProgress?View.VISIBLE:View.GONE);
        cancel.setEnabled(validatingId<0);
        action.setVisibility(inProgress?View.GONE:View.VISIBLE);
        action.setText(download.success() && validationError==null?"Review downloaded APK":
                download.status==DownloadManager.STATUS_FAILED || validationError!=null?"Retry download":
                        installed==null?"Download Shizuku":"Get selected Shizuku build");
    }

    private void poll() {
        main.removeCallbacks(ticker);
        if (closed) return;
        download=query(downloadId);
        if (download.success() && validatingId<0 && validatedId!=downloadId && validationError==null)
            validate(downloadId);
        updateView();
        if (active && summary!=null && (download.running() || validatingId>=0 || checking)) main.postDelayed(ticker,750);
    }
    private DownloadState query(long id) {
        if (id<0) return DownloadState.none();
        try (Cursor rows=manager.query(new DownloadManager.Query().setFilterById(id))) {
            if (rows!=null && rows.moveToFirst()) return new DownloadState(
                    rows.getInt(rows.getColumnIndexOrThrow(DownloadManager.COLUMN_STATUS)),
                    rows.getLong(rows.getColumnIndexOrThrow(DownloadManager.COLUMN_BYTES_DOWNLOADED_SO_FAR)),
                    rows.getLong(rows.getColumnIndexOrThrow(DownloadManager.COLUMN_TOTAL_SIZE_BYTES)),
                    rows.getInt(rows.getColumnIndexOrThrow(DownloadManager.COLUMN_REASON)));
        } catch (RuntimeException ignored) {}
        return new DownloadState(DownloadManager.STATUS_FAILED,0,-1,0);
    }
    private void action() {
        if (download.success() && validationError==null && validatedId==downloadId) {
            review(); return;
        }
        Runnable start=() -> {
            resetTracked(true);
            if (release!=null && !failed && fresh(System.currentTimeMillis(),checked,DOWNLOAD_INTERVAL)) enqueue(release);
            else { queued=true; check(); }
        };
        if (mismatch(source)) ui.confirm("Different Shizuku signer",
                "This flavor uses a different signing key from the installed Shizuku. Android will not update it in place. "
                        +"You may need to remove the existing app manually and set up Shizuku again; authorizations may be lost. "
                        +"Vyperia will not uninstall anything. Download the selected APK anyway?",
                "Download APK",start);
        else start.run();
    }
    private void check() {
        if (closed || checking) { updateView(); return; }
        Source requested=source;
        long requestGeneration=++generation;
        checking=true; tried=System.currentTimeMillis();
        updateView();
        worker.execute(() -> {
            Release fetched=null;
            try { fetched=fetch(requested); } catch (Exception ignored) {}
            Release result=fetched;
            ui.runOnUiThread(() -> finish(requested,requestGeneration,result));
        });
    }
    private void finish(Source requested,long requestGeneration,Release latest) {
        if (closed || requested!=source || requestGeneration!=generation) return;
        boolean wanted=queued;
        checking=false; queued=false;
        failed=latest==null;
        if (latest!=null) {
            release=latest; checked=System.currentTimeMillis();
            String key=source.name();
            prefs.edit().putString(key+"_tag",latest.tag).putString(key+"_url",latest.url)
                    .putLong(key+"_size",latest.size).putString(key+"_sha",latest.sha)
                    .putLong(key+"_checked",checked).apply();
        }
        updateView();
        if (wanted && latest!=null) enqueue(latest);
        else if (wanted) ui.announce("Cannot check this release source. Retry or open its release page.");
    }
    private void enqueue(Release latest) {
        try {
            DownloadManager.Request request=new DownloadManager.Request(Uri.parse(latest.url))
                    .setTitle("Shizuku "+latest.tag)
                    .setMimeType("application/vnd.android.package-archive")
                    .setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE_NOTIFY_COMPLETED);
            String filename="Vyperia-"+latest.source.name().toLowerCase(Locale.ROOT)+"-"+System.currentTimeMillis()+"-"+latest.file;
            if (Build.VERSION.SDK_INT>=29) request.setDestinationInExternalPublicDir(Environment.DIRECTORY_DOWNLOADS,filename);
            else request.setDestinationInExternalFilesDir(ui,Environment.DIRECTORY_DOWNLOADS,filename);
            downloadId=manager.enqueue(request);
            prefs.edit().putLong("tracked_v2",downloadId).putString("tracked_source",latest.source.name())
                    .putLong("tracked_size",latest.size).putString("tracked_sha",latest.sha)
                    .putString("tracked_tag",latest.tag).apply();
            poll();
        } catch (RuntimeException e) {
            ui.announce("Could not start download. Use the selected release page.");
            updateView();
        }
    }
    private void cancel() {
        if (validatingId>=0) return;
        if (checking && queued) { queued=false; updateView(); return; }
        resetTracked(true);
        ui.announce("Shizuku download canceled.");
        poll();
    }
    private void resetTracked(boolean remove) {
        if (remove && downloadId>=0 && (!download.success() || validationError!=null)) {
            try { manager.remove(downloadId); } catch (RuntimeException ignored) {}
        }
        downloadId=-1; validatedId=-1; validatingId=-1; validationError=null;
        download=DownloadState.none();
        prefs.edit().remove("tracked_v2").remove("tracked_source").remove("tracked_size")
                .remove("tracked_sha").remove("tracked_tag").apply();
    }

    private void validate(long id) {
        Source expected=Source.from(prefs.getString("tracked_source",source.name()));
        long expectedSize=prefs.getLong("tracked_size",-1);
        String sha=prefs.getString("tracked_sha","");
        validatingId=id;
        worker.execute(() -> {
            String error=null;
            File temp=null;
            try {
                Uri uri=manager.getUriForDownloadedFile(id);
                if (uri==null) throw new IOException("Downloaded file unavailable.");
                temp=File.createTempFile("verified-shizuku-", ".apk", ui.getCacheDir());
                MessageDigest digest=MessageDigest.getInstance("SHA-256");
                long bytes=0;
                try (InputStream input=ui.getContentResolver().openInputStream(uri);
                     FileOutputStream out=new FileOutputStream(temp)) {
                    if (input==null) throw new IOException("Cannot read downloaded APK.");
                    byte[] data=new byte[32768]; int n;
                    while ((n=input.read(data))!=-1) {
                        bytes+=n;
                        if (bytes>MAX_SIZE || expectedSize>0 && bytes>expectedSize) throw new IOException("File exceeds expected size.");
                        digest.update(data,0,n); out.write(data,0,n);
                    }
                }
                if (bytes<=0 || expectedSize>0 && bytes!=expectedSize) throw new IOException("Unexpected file size.");
                if (!sha.isEmpty() && !hex(digest.digest()).equals(sha)) throw new IOException("SHA-256 mismatch.");
                PackageInfo apk=ui.getPackageManager().getPackageArchiveInfo(temp.getAbsolutePath(),signatureFlags());
                if (apk==null || !ShizukuAccess.PKG.equals(apk.packageName)) throw new IOException("Unexpected APK package.");
                if (!expected.fingerprint.equals(installedSigner(apk))) throw new IOException("APK signer's certificate is not the expected release key.");
            } catch (Exception e) { error=e.getMessage()==null?"Could not validate APK.":e.getMessage(); }
            finally { if(temp!=null)temp.delete(); }
            String result=error;
            ui.runOnUiThread(() -> {
                if(closed || id!=downloadId)return;
                validatingId=-1;
                validatedId=result==null?id:-1;
                validationError=result;
                if (result!=null) {
                    try { manager.remove(id); } catch (RuntimeException ignored) {}
                    download=DownloadState.none();
                }
                updateView();
            });
        });
    }
    private void review() {
        Source downloaded=Source.from(prefs.getString("tracked_source",source.name()));
        if (mismatch(downloaded)) {
            ui.confirm("Installed Shizuku has a different signature",
                    "The downloaded package is valid, but Android cannot upgrade the installed Shizuku with this signing key. "
                            +"Vyperia will not uninstall or replace your installed app. You can review the APK in Downloads, "
                            +"and decide manually whether to switch builds.",
                    "Open Downloads",this::openDownloads);
            return;
        }
        ui.confirm("Review Shizuku APK","The package and signing certificate match the selected release. "
                        +"Open Downloads to review the APK and let Android's installer ask for your confirmation. "
                        +"Nothing is installed automatically.","Open Downloads",this::openDownloads);
    }
    private void openDownloads() {
        ui.open(new Intent(DownloadManager.ACTION_VIEW_DOWNLOADS),null);
    }

    private static boolean fresh(long now,long then,long age) { return then>0 && now>=then && now-then<age; }
    private static String hex(byte[] value) {
        StringBuilder out=new StringBuilder(value.length*2);
        for (byte b:value) out.append(String.format(Locale.ROOT,"%02x",b&255));
        return out.toString();
    }
    static Release fetch(Source source) throws Exception {
        HttpURLConnection net=(HttpURLConnection)new URL(source.api()).openConnection();
        net.setConnectTimeout(7000);
        net.setReadTimeout(7000);
        net.setInstanceFollowRedirects(false);
        net.setRequestProperty("Accept","application/vnd.github+json");
        net.setRequestProperty("User-Agent","Vyperia-Optimizer-Android");
        try {
            if (net.getResponseCode()!=HttpURLConnection.HTTP_OK) throw new IOException("GitHub did not return a release.");
            try (InputStream in=net.getInputStream(); ByteArrayOutputStream body=new ByteArrayOutputStream()) {
                byte[] buffer=new byte[4096]; int n;
                while((n=in.read(buffer))!=-1) {
                    if(body.size()+n>262144) throw new IOException("Release metadata too large.");
                    body.write(buffer,0,n);
                }
                return parse(source,new JSONObject(new String(body.toByteArray(),StandardCharsets.UTF_8)));
            }
        } finally { net.disconnect(); }
    }
    static Release parse(Source source,JSONObject row) throws Exception {
        if(row.optBoolean("draft")||row.optBoolean("prerelease"))throw new IOException("No stable release.");
        String tag=row.getString("tag_name");
        JSONArray assets=row.getJSONArray("assets");
        Release result=null;
        for(int i=0;i<assets.length();i++) {
            JSONObject asset=assets.getJSONObject(i);
            String name=asset.optString("name");
            if(!APK.matcher(name).matches() || !asset.optString("state").equals("uploaded")
                    || name.toLowerCase(Locale.ROOT).contains("debug"))continue;
            String digest=asset.optString("digest","");
            if(digest.equals("null"))digest="";
            if(digest.startsWith("sha256:"))digest=digest.substring(7);
            try {
                Release candidate=release(source,tag,asset.getString("browser_download_url"),asset.optLong("size",-1),digest);
                if(candidate.file.equals(name) &&(result==null||name.endsWith("-release.apk")))result=candidate;
            } catch(IllegalArgumentException ignored){}
        }
        if(result==null)throw new IOException("No suitable Shizuku APK in release.");
        return result;
    }
    static Release release(Source source,String tag,String url,long size,String sha) {
        Matcher match=VERSION.matcher(tag);
        if (!match.matches() || !url.startsWith(source.assets()+tag+"/") || size<=0 || size>MAX_SIZE
                || !sha.isEmpty()&&!SHA.matcher(sha).matches())
            throw new IllegalArgumentException("Invalid release metadata.");
        String file=url.substring((source.assets()+tag+"/").length());
        if (!APK.matcher(file).matches() || !file.toLowerCase(Locale.ROOT).startsWith("shizuku-"))
            throw new IllegalArgumentException("Invalid APK filename.");
        return new Release(source,tag,url,file,size,sha);
    }
    static final class Release {
        final Source source;
        final String tag,url,file,sha;
        final long size;
        Release(Source source,String tag,String url,String file,long size,String sha) {
            this.source=source;this.tag=tag;this.url=url;this.file=file;this.size=size;this.sha=sha;
        }
    }
    static final class DownloadState {
        final int status,reason;
        final long bytes,total;
        DownloadState(int status,long bytes,long total,int reason) {
            this.status=status;this.bytes=bytes;this.total=total;this.reason=reason;
        }
        static DownloadState none(){return new DownloadState(0,0,-1,0);}
        boolean running(){return status==DownloadManager.STATUS_PENDING||status==DownloadManager.STATUS_RUNNING||status==DownloadManager.STATUS_PAUSED;}
        boolean success(){return status==DownloadManager.STATUS_SUCCESSFUL;}
        String label(){return status==DownloadManager.STATUS_PENDING?"Waiting":status==DownloadManager.STATUS_PAUSED?"Paused by Android":"Downloading";}
    }
}
