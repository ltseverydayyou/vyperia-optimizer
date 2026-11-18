package com.vyperia.optimizer;

import android.Manifest;
import android.app.Activity;
import android.app.ActivityManager;
import android.app.AlertDialog;
import android.app.usage.StorageStats;
import android.content.ActivityNotFoundException;
import android.content.ComponentName;
import android.content.Intent;
import android.content.ServiceConnection;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.content.res.ColorStateList;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.net.Uri;
import android.os.BatteryManager;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;
import android.os.StatFs;
import android.provider.Settings;
import android.text.Editable;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import java.io.File;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.concurrent.Callable;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import org.json.JSONObject;
import rikka.shizuku.Shizuku;

public final class MainActivity extends Activity {
    private static final int PERMISSION = 301;
    private static final int LEGACY_STORAGE = 302;
    private static final String[] TABS = {"Overview", "Apps", "Cleaner", "Tweaks", "Recovery"};
    private static final String[] ICONS = {"home", "apps", "clean", "tune", "shield"};
    private static final String[] FILTERS = {"User", "System", "Disabled", "All", "Games", "Debloat", "Unused"};
    private static final int UNUSED = 6;
    private static final String[] TOOLS = {"General", "Graphics", "Battery", "Network", "Display", "Root"};
    private static final int ROOT = 5;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final Set<Cleaner.Entry> selected = new LinkedHashSet<>();
    private final Set<OptimizerState.App> appSelected = new LinkedHashSet<>();
    private SharedPreferences prefs;
    OptimizerState state;
    private TweakTools tools;
    private RootTools rootTools;
    IOptimizerShell shell;
    private Shizuku.UserServiceArgs shellArgs;
    private boolean binding, cacheOnly, busy, destroyed;
    private int page, filter, appOffset, fileOffset, toolTab;
    String graphicsQuery = "";
    boolean onlyGames = true;
    JSONObject device = new JSONObject();
    private String query = "";
    private String message = "";
    private String cleanDir = "Downloads";
    private String fileQuery = "";
    private boolean largeOnly;
    private boolean duplicatesOnly;
    List<OptimizerState.App> apps;
    private Cleaner.Scan cleanScan;
    private File scannedRoot;
    private Set<String> unusedApps;
    LinearLayout body;
    private LinearLayout root, bar, appRows;
    private ScrollView scroll;
    private TextView status;
    int text, muted;
    private int bg, panel, raised, line, accent, accentInk, accentSoft;
    private boolean light;

    private final Shizuku.OnBinderReceivedListener received = () -> {
        if (!destroyed) updateConnectionStatus();
    };
    private final Shizuku.OnBinderDeadListener dead = () -> {
        shell = null;
        binding = false;
        cacheOnly = false;
        device = new JSONObject();
        if (!destroyed) { updateConnectionStatus(); if (!busy) render(false); }
    };
    private final Shizuku.OnRequestPermissionResultListener permission = (request, granted) -> {
        if (request != PERMISSION || destroyed) return;
        if (granted == PackageManager.PERMISSION_GRANTED) bindShell();
        else announce("Shizuku permission was declined.");
    };
    private final ServiceConnection connection = new ServiceConnection() {
        @Override public void onServiceConnected(ComponentName name, IBinder binder) {
            if (destroyed) return;
            binding = false;
            shell = IOptimizerShell.Stub.asInterface(binder);
            main.removeCallbacks(bindTimeout);
            IOptimizerShell current = shell;
            task("Checking Shizuku access…", () -> {
                boolean cache = current.cacheAvailable();
                JSONObject details;
                try { details = new JSONObject(current.deviceInfo()); }
                catch (Exception e) { details = new JSONObject(); }
                return new ConnectionInfo(cache, details);
            }, result -> {
                if (shell == current) {
                    cacheOnly = result.cache;
                    device = result.details;
                    render(false);
                    announce(cacheOnly ? "Shizuku connected · cache-only cleanup available" : "Shizuku connected");
                    if (page == 3 && toolTab == 1 && apps == null) refreshApps(false);
                }
            });
        }
        @Override public void onServiceDisconnected(ComponentName name) {
            if (destroyed) return;
            shell = null;
            binding = false;
            cacheOnly = false;
            device = new JSONObject();
            updateConnectionStatus();
            if (!busy) render(false);
        }
    };
    private final Runnable bindTimeout = () -> {
        if (binding && !destroyed) {
            binding = false;
            try { Shizuku.unbindUserService(shellArgs, connection, true); }
            catch (RuntimeException ignored) { }
            render(false);
            announce("Shizuku did not connect. Check that it is running and try again.");
        }
    };

    @Override public void onCreate(Bundle saved) {
        prefs = getSharedPreferences("options", MODE_PRIVATE);
        palette();
        setTheme(light ? R.style.OptimizerLight : R.style.OptimizerDark);
        super.onCreate(saved);
        state = new OptimizerState(getApplicationContext());
        tools = new TweakTools(this);
        rootTools = new RootTools(this);
        if (saved != null) {
            page = saved.getInt("page");
            toolTab = saved.getInt("toolTab");
            graphicsQuery = saved.getString("graphicsQuery", "");
            onlyGames = saved.getBoolean("onlyGames", true);
            filter = saved.getInt("filter");
            query = saved.getString("query", "");
            cleanDir = saved.getString("folder", "Downloads");
            fileQuery = saved.getString("fileQuery", "");
            largeOnly = saved.getBoolean("large");
            duplicatesOnly = saved.getBoolean("duplicates");
        }
        shellArgs = new Shizuku.UserServiceArgs(new ComponentName(this, OptimizerShell.class))
                .processNameSuffix("optimizer_shell").tag("optimizer").daemon(false).version(5);
        render(true);
        Shizuku.addBinderReceivedListenerSticky(received, main);
        Shizuku.addBinderDeadListener(dead, main);
        Shizuku.addRequestPermissionResultListener(permission, main);
    }
    @Override protected void onSaveInstanceState(Bundle out) {
        out.putInt("page", page);
        out.putInt("toolTab", toolTab);
        out.putString("graphicsQuery", graphicsQuery);
        out.putBoolean("onlyGames", onlyGames);
        out.putInt("filter", filter);
        out.putString("query", query);
        out.putString("folder", cleanDir);
        out.putString("fileQuery", fileQuery);
        out.putBoolean("large", largeOnly);
        out.putBoolean("duplicates", duplicatesOnly);
        super.onSaveInstanceState(out);
    }
    @Override protected void onResume() {
        super.onResume();
        if (!busy && !destroyed && body != null) {
            if (page == 0 || page == 2 || page == 3 || page == 5) render(false);
            if (page == 1) refreshApps();
            if (page == 3 && toolTab == 1 && apps == null) refreshApps(false);
        }
    }
    @Override public void onConfigurationChanged(android.content.res.Configuration config) {
        super.onConfigurationChanged(config);
        if (!busy && !destroyed && body != null) render(false);
    }
    @Override protected void onDestroy() {
        destroyed = true;
        Shizuku.removeBinderReceivedListener(received);
        Shizuku.removeBinderDeadListener(dead);
        Shizuku.removeRequestPermissionResultListener(permission);
        main.removeCallbacksAndMessages(null);
        if (shell != null || binding) {
            try { Shizuku.unbindUserService(shellArgs, connection, true); } catch (RuntimeException ignored) { }
        }
        worker.shutdown();
        super.onDestroy();
    }
    private static final class ConnectionInfo {
        final boolean cache;
        final JSONObject details;
        ConnectionInfo(boolean cache, JSONObject details) { this.cache = cache; this.details = details; }
    }
    private void palette() {
        light = prefs.getBoolean("light", false);
        bg = color(light ? "#F7F3FD" : "#100D19");
        panel = color(light ? "#FFFFFF" : "#1B1629");
        raised = color(light ? "#F2EAFB" : "#241C37");
        text = color(light ? "#211333" : "#F5F0FC");
        muted = color(light ? "#5C4D72" : "#C2B6D3");
        line = color(light ? "#E4DBF1" : "#332747");
        String choice = prefs.getString("accent", "Purple");
        String[] shades;
        switch (choice) {
            case "Mint": shades = new String[]{"#9CE6CF", "#1B6955", "#183B33", "#D6F3E7"}; break;
            case "Blue": shades = new String[]{"#A8CBFF", "#174E9C", "#1E3352", "#E3EEFF"}; break;
            case "Rose": shades = new String[]{"#F9ABCF", "#943562", "#49243C", "#FBE2EF"}; break;
            default: shades = new String[]{"#C2ABFF", "#633CB3", "#392752", "#EEE3FF"};
        }
        accent = color(shades[light ? 1 : 0]);
        accentSoft = color(shades[light ? 3 : 2]);
        accentInk = light ? Color.WHITE : color("#201130");
    }
    private static int color(String value) { return Color.parseColor(value); }
    int dp(float value) { return (int) (getResources().getDisplayMetrics().density * value + .5f); }
    int accentColor() { return accent; }
    LinearLayout column() { LinearLayout v = new LinearLayout(this); v.setOrientation(LinearLayout.VERTICAL); return v; }
    private LinearLayout row() { LinearLayout v = new LinearLayout(this); v.setGravity(Gravity.CENTER_VERTICAL); return v; }
    TextView text(String value, int size, int color, boolean bold) {
        TextView v = new TextView(this);
        v.setText(value);
        v.setTextSize(size);
        v.setTextColor(color);
        v.setIncludeFontPadding(false);
        if (bold) v.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL));
        return v;
    }
    private GradientDrawable fill(int color, int radius, int border) {
        GradientDrawable v = new GradientDrawable();
        v.setColor(color);
        v.setCornerRadius(dp(radius));
        if (border != 0) v.setStroke(dp(1), border);
        return v;
    }
    private Drawable touch(int color, int radius, int border) {
        return new RippleDrawable(ColorStateList.valueOf(light ? 0x16000000 : 0x22FFFFFF),
                fill(color, radius, border), null);
    }
    void gap(LinearLayout parent, int height) { parent.addView(new View(this), new LinearLayout.LayoutParams(1, dp(height))); }
    private void space(LinearLayout parent) { parent.addView(new View(this), new LinearLayout.LayoutParams(dp(8), 1)); }
    void push(LinearLayout parent, View v) { parent.addView(v, new LinearLayout.LayoutParams(-1, -2)); }
    private void weight(LinearLayout parent, View v) { parent.addView(v, new LinearLayout.LayoutParams(0, -2, 1)); }
    TextView button(String label, boolean primary, Runnable action) {
        TextView view = text(label, 13, primary ? accentInk : text, true);
        view.setGravity(Gravity.CENTER);
        view.setPadding(dp(11), dp(9), dp(11), dp(9));
        view.setMinHeight(dp(44));
        view.setBackground(touch(primary ? accent : raised, 9, primary ? 0 : line));
        view.setOnClickListener(v -> { if (!busy) action.run(); });
        view.setFocusable(true);
        return view;
    }
    void buttons(LinearLayout parent, String left, Runnable a, String right, Runnable b) {
        LinearLayout row = row();
        weight(row, button(left, true, a));
        space(row);
        weight(row, button(right, false, b));
        push(parent, row);
    }
    LinearLayout card(LinearLayout parent) {
        LinearLayout card = column();
        card.setPadding(dp(15), dp(15), dp(15), dp(15));
        card.setBackground(fill(panel, 14, line));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, -2);
        lp.bottomMargin = dp(11);
        parent.addView(card, lp);
        return card;
    }
    EditText searchField(String hint, String label, String value) {
        EditText search = new EditText(this);
        search.setSingleLine(true);
        search.setTextSize(14);
        search.setTextColor(text);
        search.setHintTextColor(muted);
        search.setHint(hint);
        search.setContentDescription(label);
        search.setText(value);
        search.setPadding(dp(13), dp(8), dp(13), dp(8));
        search.setMinHeight(dp(46));
        search.setBackground(fill(panel, 9, line));
        return search;
    }
    private void heading(String title, String desc) {
        push(body, text(title, 31, text, true));
        gap(body, 6);
        push(body, text(desc, 14, muted, false));
        gap(body, 20);
    }
    void cardText(LinearLayout card, String title, String desc) {
        push(card, text(title, 17, text, true));
        if (desc != null && !desc.isEmpty()) { gap(card, 6); push(card, text(desc, 13, muted, false)); }
    }

    void render(boolean reset) {
        if (destroyed) return;
        int y = reset || scroll == null ? 0 : scroll.getScrollY();
        root = column();
        root.setBackgroundColor(bg);
        bar = null;
        getWindow().getDecorView();
        if (Build.VERSION.SDK_INT >= 30) {
            getWindow().setDecorFitsSystemWindows(false);
            WindowInsetsController controls = getWindow().getInsetsController();
            if (controls != null) {
                int flags = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS | WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
                controls.setSystemBarsAppearance(light ? flags : 0, flags);
            }
            root.setOnApplyWindowInsetsListener((view, info) -> {
                android.graphics.Insets safe = info.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                android.graphics.Insets ime = info.getInsets(WindowInsets.Type.ime());
                view.setPadding(safe.left, safe.top, safe.right, Math.max(safe.bottom, ime.bottom));
                if (bar != null) bar.setVisibility(info.isVisible(WindowInsets.Type.ime()) ? View.GONE : View.VISIBLE);
                return info;
            });
        } else {
            root.setFitsSystemWindows(true);
            getWindow().setStatusBarColor(bg);
            getWindow().setNavigationBarColor(bg);
        }
        setContentView(root);
        root.setFocusableInTouchMode(true);
        root.requestFocus();

        LinearLayout top = row();
        top.setPadding(dp(19), dp(12), dp(17), dp(9));
        ImageView app = new ImageView(this);
        app.setImageResource(R.drawable.ic_vyperia);
        top.addView(app, new LinearLayout.LayoutParams(dp(40), dp(40)));
        space(top);
        LinearLayout brand = column();
        push(brand, text("Vyperia Optimizer", 16, text, true));
        gap(brand, 3);
        push(brand, text("Android  ·  v" + version(), 11, muted, false));
        weight(top, brand);
        Icon settings = new Icon("settings", accent);
        settings.setBackground(touch(raised, 9, line));
        settings.setContentDescription("Settings");
        settings.setFocusable(true);
        settings.setOnClickListener(v -> go(5));
        top.addView(settings, new LinearLayout.LayoutParams(dp(43), dp(43)));
        push(root, top);

        scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        scroll.setClipToPadding(false);
        body = column();
        body.setPadding(dp(18), dp(16), dp(18), dp(12));
        scroll.addView(body, new ScrollView.LayoutParams(-1, -2));
        root.addView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        status = text(message, 11, accent, false);
        status.setPadding(dp(18), dp(3), dp(18), dp(5));
        status.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        status.setVisibility(message.isEmpty() ? View.GONE : View.VISIBLE);
        push(root, status);

        bar = row();
        bar.setBackgroundColor(panel);
        bar.setPadding(dp(6), dp(6), dp(6), dp(4));
        for (int i = 0; i < TABS.length; i++) {
            int dest = i;
            boolean active = page == i;
            LinearLayout cell = column();
            cell.setGravity(Gravity.CENTER);
            cell.setPadding(0, dp(6), 0, dp(6));
            cell.setBackground(touch(active ? accentSoft : panel, 9, 0));
            Icon icon = new Icon(ICONS[i], active ? accent : muted);
            cell.addView(icon, new LinearLayout.LayoutParams(dp(23), dp(23)));
            gap(cell, 4);
            push(cell, centered(TABS[i], active ? accent : muted, active));
            cell.setSelected(active);
            cell.setContentDescription(TABS[i]);
            cell.setFocusable(true);
            cell.setOnClickListener(v -> go(dest));
            weight(bar, cell);
        }
        push(root, bar);
        switch (page) {
            case 1: showApps(); break;
            case 2: showCleaner(); break;
            case 3: showTweaks(); break;
            case 4: showRecovery(); break;
            case 5: showSettings(); break;
            default: showOverview();
        }
        if (y != 0) scroll.post(() -> scroll.scrollTo(0, y));
        root.requestApplyInsets();
    }
    private TextView centered(String label, int ink, boolean bold) {
        TextView tv = text(label, 10, ink, bold);
        tv.setGravity(Gravity.CENTER);
        tv.setMaxLines(1);
        return tv;
    }
    private void go(int dest) {
        if (busy || dest == page) return;
        page = dest;
        message = "";
        render(true);
        if (page == 1 && apps == null) refreshApps();
        if (page == 3 && toolTab == 1 && apps == null) refreshApps(false);
    }
    private void openTool(int choice) {
        if (busy) return;
        toolTab = choice;
        if (page != 3) { go(3); return; }
        render(true);
        if (toolTab == 1 && apps == null) refreshApps(false);
    }
    void announce(String msg) {
        message = msg;
        if (status != null) {
            status.setText(msg);
            status.setVisibility(msg.isEmpty() ? View.GONE : View.VISIBLE);
        }
    }
    private void updateConnectionStatus() {
        if (busy || page != 0 && page != 5) return;
        render(false);
    }
    private void connect() {
        try {
            if (!Shizuku.pingBinder()) {
                openAppOrSite("moe.shizuku.privileged.api", "https://shizuku.rikka.app/");
                announce("Start Shizuku, then return and select Connect.");
            } else if (Shizuku.checkSelfPermission() == PackageManager.PERMISSION_GRANTED) bindShell();
            else if (Shizuku.shouldShowRequestPermissionRationale()) {
                announce("Allow Vyperia Optimizer from Shizuku’s authorized apps.");
                openAppOrSite("moe.shizuku.privileged.api", "https://shizuku.rikka.app/");
            } else Shizuku.requestPermission(PERMISSION);
        } catch (RuntimeException e) { error(e); }
    }
    private void bindShell() {
        if (binding || shell != null) return;
        try {
            binding = true;
            Shizuku.bindUserService(shellArgs, connection);
            main.postDelayed(bindTimeout, 12000);
            announce("Connecting to Shizuku…");
        } catch (RuntimeException e) { binding = false; error(e); }
    }
    private void disconnect() {
        try {
            Shizuku.unbindUserService(shellArgs, connection, true);
            shell = null;
            binding = false;
            cacheOnly = false;
            device = new JSONObject();
            render(false);
            announce("Shizuku disconnected");
        } catch (RuntimeException e) { error(e); }
    }
    boolean connected() { return shell != null && shell.asBinder().isBinderAlive(); }
    void linkShizuku(LinearLayout card) {
        gap(card, 12);
        push(card, button(connected() ? "Disconnect Shizuku" : "Connect Shizuku", !connected(),
                connected() ? this::disconnect : this::connect));
    }
    private String version() {
        try { return getPackageManager().getPackageInfo(getPackageName(), 0).versionName; }
        catch (PackageManager.NameNotFoundException e) { return "1.0.1"; }
    }
    private void showOverview() {
        heading("Overview", AndroidTools.device() + "  ·  Android " + Build.VERSION.RELEASE);
        LinearLayout storage = card(body);
        StatFs disk = new StatFs(Environment.getDataDirectory().getAbsolutePath());
        long total = disk.getTotalBytes(), free = disk.getAvailableBytes();
        cardText(storage, "Device storage", AndroidTools.bytes(free) + " free of " + AndroidTools.bytes(total));
        gap(storage, 12);
        progress(storage, total == 0 ? 0 : (double) (total - free) / total);
        gap(storage, 10);
        push(storage, button("Review files", false, () -> go(2)));

        LinearLayout ram = card(body);
        ActivityManager.MemoryInfo info = new ActivityManager.MemoryInfo();
        getSystemService(ActivityManager.class).getMemoryInfo(info);
        cardText(ram, "Memory", AndroidTools.bytes(info.availMem) + " available of " + AndroidTools.bytes(info.totalMem));
        gap(ram, 10);
        progress(ram, info.totalMem == 0 ? 0 : (double) (info.totalMem - info.availMem) / info.totalMem);

        LinearLayout access = card(body);
        cardText(access, connected() ? "Shizuku connected" : "Shizuku",
                connected() ? "App freezing, recovery, and system tweaks are available."
                        : "Connect for app freezing, animation scales, screen timeout, and supported cache cleanup.");
        linkShizuku(access);
        LinearLayout quick = card(body);
        BatteryManager battery = getSystemService(BatteryManager.class);
        int percent = battery.getIntProperty(BatteryManager.BATTERY_PROPERTY_CAPACITY);
        String power = percent < 0 || percent > 100 ? "Battery level unavailable" : percent + "% battery";
        if (battery.isCharging()) power += "  ·  Charging";
        int thermal = Build.VERSION.SDK_INT >= 29 ? getSystemService(PowerManager.class).getCurrentThermalStatus() : -1;
        if (thermal >= 0 && thermal <= 6) power += "\nThermal: " + new String[]{"Normal", "Light", "Moderate", "Severe",
                "Critical", "Emergency", "Shutdown"}[thermal];
        cardText(quick, "Device settings", power);
        gap(quick, 10);
        buttons(quick, "Battery saver", () -> settings(Settings.ACTION_BATTERY_SAVER_SETTINGS),
                "Display", () -> settings(Settings.ACTION_DISPLAY_SETTINGS));
        gap(quick, 8);
        buttons(quick, "Graphics and games", () -> openTool(1),
                "Network tools", () -> openTool(3));
        gap(quick, 8);
        buttons(quick, "App battery usage", () -> settings(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS),
                "Private DNS", () -> open(new Intent("android.settings.PRIVATE_DNS_SETTINGS"), Settings.ACTION_WIRELESS_SETTINGS));
    }
    private void progress(LinearLayout parent, double ratio) {
        LinearLayout track = row();
        track.setBackground(fill(raised, 6, 0));
        double val = Math.max(0, Math.min(1, ratio));
        View used = new View(this);
        used.setBackground(fill(accent, 6, 0));
        track.addView(used, new LinearLayout.LayoutParams(0, dp(6), (float) val));
        track.addView(new View(this), new LinearLayout.LayoutParams(0, dp(6), (float) (1 - val)));
        push(parent, track);
    }

    private void refreshApps() { refreshApps(true); }

    void refreshApps(boolean announceCount) {
        String prior = message;
        boolean showUnused = filter == UNUSED;
        task("Reading installed apps…", () -> {
            List<OptimizerState.App> list = state.apps();
            Set<String> unused = null;
            if (showUnused) try { unused = state.unusedApps(); } catch (SecurityException ignored) { }
            return new AppInventory(list, unused);
        }, inventory -> {
            apps = inventory.apps;
            unusedApps = inventory.unused;
            appSelected.clear();
            appOffset = 0;
            render(false);
            announce(announceCount ? apps.size() + " apps found" : prior);
        });
    }
    private static final class AppInventory {
        final List<OptimizerState.App> apps;
        final Set<String> unused;
        AppInventory(List<OptimizerState.App> apps, Set<String> unused) { this.apps = apps; this.unused = unused; }
    }
    private void showApps() {
        heading("Apps", "Find apps, review storage, or freeze selected packages with Shizuku.");
        LinearLayout filters = row();
        LinearLayout extra = row();
        for (int i = 0; i < FILTERS.length; i++) {
            int dest = i;
            LinearLayout bucket = i < 3 ? filters : extra;
            if (i != 0 && i != 3) space(bucket);
            weight(bucket, button(FILTERS[i], filter == i, () -> filterApps(dest)));
        }
        push(body, filters);
        gap(body, 6);
        push(body, extra);
        gap(body, 10);
        EditText search = searchField("Search app name or package", "Search apps", query);
        push(body, search);
        gap(body, 10);
        buttons(body, "Refresh apps", this::refreshApps,
                state.hasUsage() ? "Storage settings" : "Grant usage access",
                () -> settings(state.hasUsage() ? Settings.ACTION_INTERNAL_STORAGE_SETTINGS : Settings.ACTION_USAGE_ACCESS_SETTINGS));
        gap(body, 8);
        if (connected()) {
            push(body, button("Review freeze selection", true, this::freezeSelection));
            gap(body, 9);
        } else {
            push(body, button("Connect Shizuku", false, this::connect));
            gap(body, 9);
        }
        appRows = column();
        push(body, appRows);
        search.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence value, int start, int count, int after) { }
            @Override public void onTextChanged(CharSequence value, int start, int before, int count) {
                query = value.toString(); appOffset = 0;
                main.removeCallbacks(drawAppRows);
                main.postDelayed(drawAppRows, 150);
            }
            @Override public void afterTextChanged(Editable value) { }
        });
        drawApps();
    }
    private void filterApps(int dest) {
        filter = dest;
        appOffset = 0;
        appSelected.clear();
        render(false);
        if (dest == UNUSED && state.hasUsage()) refreshApps(false);
    }
    private final Runnable drawAppRows = () -> { if (!destroyed && page == 1) drawApps(); };
    private void drawApps() {
        if (appRows == null) return;
        appRows.removeAllViews();
        if (apps == null) { push(appRows, text("Loading installed apps…", 14, muted, false)); return; }
        if (filter == UNUSED) {
            String caption = !state.hasUsage() ? "Grant usage access to review apps you haven’t opened recently."
                    : unusedApps == null ? "Android hasn’t supplied usage history yet."
                    : "These apps were installed at least 30 days ago and have no recorded opens in that period. They may still work in the background.";
            push(appRows, text(caption, 13, muted, false));
            gap(appRows, 9);
            if (unusedApps == null || !state.hasUsage()) return;
        }
        String key = query.trim().toLowerCase(Locale.ROOT);
        List<OptimizerState.App> found = new ArrayList<>();
        for (OptimizerState.App app : apps) {
            if (filter == 0 && app.system() || filter == 1 && !app.system() || filter == 2 && app.info.enabled
                    || filter == 4 && !TweakTools.isGame(app) || filter == 5 && !(app.system() && app.allowed)
                    || filter == UNUSED && !unusedApps.contains(app.pkg())) continue;
            if (key.isEmpty() || (app.name + " " + app.pkg()).toLowerCase(Locale.ROOT).contains(key)) found.add(app);
        }
        int size = found.size(), end = Math.min(size, appOffset + 25);
        TextView count = text(size + " matching apps" + (appSelected.isEmpty() ? "" : "  ·  " + appSelected.size() + " selected"),
                12, muted, true);
        push(appRows, count);
        gap(appRows, 9);
        for (int i = appOffset; i < end; i++) appRow(found.get(i), count, size);
        if (size > 25) {
            LinearLayout nav = row();
            if (appOffset > 0) weight(nav, button("Previous", false, () -> { appOffset -= 25; drawApps(); scroll.smoothScrollTo(0, 0); }));
            if (end < size) {
                if (appOffset > 0) space(nav);
                weight(nav, button("Next", false, () -> { appOffset += 25; drawApps(); scroll.smoothScrollTo(0, 0); }));
            }
            push(appRows, nav);
        }
    }
    private void appRow(OptimizerState.App app, TextView count, int size) {
        LinearLayout border = card(appRows);
        border.setPadding(dp(11), dp(10), dp(9), dp(10));
        LinearLayout r = row();
        ImageView icon = new ImageView(this);
        try { icon.setImageDrawable(app.info.loadIcon(getPackageManager())); }
        catch (RuntimeException e) { icon.setImageResource(R.drawable.ic_vyperia); }
        r.addView(icon, new LinearLayout.LayoutParams(dp(37), dp(37)));
        space(r);
        LinearLayout data = column();
        TextView name = text(app.name, 15, text, true);
        push(data, name);
        gap(data, 4);
        TextView detail = text(app.pkg(), 11, muted, false);
        detail.setMaxLines(2);
        push(data, detail);
        gap(data, 3);
        push(data, text(!app.info.enabled ? "Disabled" : app.system() ? "System" : "Installed", 10, accent, true));
        weight(r, data);
        if (connected() && app.allowed && app.info.enabled) {
            CheckBox check = check(appSelected.contains(app), "Select " + app.name);
            check.setOnCheckedChangeListener((v, on) -> {
                if (on) appSelected.add(app); else appSelected.remove(app);
                count.setText(size + " matching apps" + (appSelected.isEmpty() ? "" : "  ·  " + appSelected.size() + " selected"));
            });
            r.addView(check);
        }
        push(border, r);
        border.setBackground(touch(panel, 14, line));
        border.setOnClickListener(v -> { if (!busy) appDetails(app); });
        border.setFocusable(true);
    }
    private CheckBox check(boolean checked, String description) {
        CheckBox box = new CheckBox(this);
        box.setChecked(checked);
        box.setButtonTintList(ColorStateList.valueOf(accent));
        box.setContentDescription(description);
        return box;
    }
    private static final class Info {
        final String enabled;
        final StorageStats stats;
        Info(String enabled, StorageStats stats) { this.enabled = enabled; this.stats = stats; }
    }
    private void appDetails(OptimizerState.App app) {
        task("Reading " + app.name + "…", () -> {
            String enabled = state.read("app:" + app.pkg());
            StorageStats stats = null;
            if (state.hasUsage()) try { stats = state.appStorage(app); } catch (Exception ignored) { }
            return new Info(enabled, stats);
        }, info -> {
            List<String> labels = new ArrayList<>();
            List<Runnable> actions = new ArrayList<>();
            add(labels, actions, "Android app info", () -> open(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                    AndroidTools.packageUri(app.pkg())), Settings.ACTION_APPLICATION_SETTINGS));
            Intent launch = getPackageManager().getLaunchIntentForPackage(app.pkg());
            if (launch != null) add(labels, actions, "Open app", () -> open(launch, null));
            if (app.allowed && connected()) {
                if (app.info.enabled)
                    add(labels, actions, "Freeze app", () -> changeApp(app, info.enabled, "3", "Freeze"));
                else add(labels, actions, "Enable app", () -> changeApp(app, info.enabled, "1", "Enable"));
                if (cacheOnly) add(labels, actions, "Clear app cache", () -> clearCache(app, info.stats, false));
            }
            if (app.allowed && !(connected() && cacheOnly) && rootTools.cacheAvailable())
                add(labels, actions, "Clear app cache with root", () -> clearCache(app, info.stats, true));
            if (!app.system() && app.allowed && !app.pkg().equals(getPackageName())) {
                add(labels, actions, "Uninstall app", () -> open(new Intent(Intent.ACTION_DELETE, AndroidTools.packageUri(app.pkg())), null));
            }
            if (app.allowed && connected()) add(labels, actions, "App tools", () -> tools.appTools(app));
            String summary = app.pkg();
            if (info.stats != null) summary += "\nApp " + AndroidTools.bytes(info.stats.getAppBytes()) +
                    "  ·  Data " + AndroidTools.bytes(Math.max(0, info.stats.getDataBytes() - info.stats.getCacheBytes())) +
                    "  ·  Cache " + AndroidTools.bytes(info.stats.getCacheBytes());
            else if (!state.hasUsage()) summary += "\nUsage access lets Vyperia show app and cache sizes.";
            if (!app.allowed) summary += "\nProtected from freezing by Vyperia.";
            choose(app.name, summary, labels, actions);
        });
    }
    private void clearCache(OptimizerState.App app, StorageStats stats, boolean useRoot) {
        String detail = stats == null ? "" : " Android reports " + AndroidTools.bytes(stats.getCacheBytes()) + " in cache.";
        confirm("Clear " + app.name + " cache?", "Android will remove temporary app files. The app may download them again." + detail,
                "Clear cache", () -> {
            IOptimizerShell current = shell;
            task("Clearing cache…", () -> {
                if (useRoot) rootTools.clearCache(app);
                else if (current == null) throw new IllegalStateException("Reconnect Shizuku and try again.");
                else require(current.clearCache(app.pkg()));
                return app.name;
            }, name -> announce(name + " cache cleared"));
        });
    }
    private void changeApp(OptimizerState.App app, String old, String newValue, String action) {
        confirm(action + " " + app.name + "?", "Vyperia saves the original app state in Recovery."
                + ("3".equals(newValue) ? " The app and its background features will stop until it is enabled again." : ""),
                action, () -> {
            IOptimizerShell current = shell;
            task(action + " in progress…", () -> {
                state.apply(current, "app:" + app.pkg(), app.name, old, newValue);
                return state.apps();
            }, list -> { apps = list; appSelected.clear(); render(false); announce(action + " complete"); });
        });
    }
    private void freezeSelection() {
        if (!connected()) { announce("Connect Shizuku to manage app states."); return; }
        if (appSelected.isEmpty()) { announce("Select apps using the checkboxes."); return; }
        List<OptimizerState.App> list = new ArrayList<>(appSelected);
        task("Checking selected app states…", () -> {
            List<String> previous = new ArrayList<>();
            for (OptimizerState.App app : list) previous.add(state.read("app:" + app.pkg()));
            return previous;
        }, previous -> {
            StringBuilder msg = new StringBuilder("Selected apps will stop running. Their original states are saved in Recovery.\n");
            for (OptimizerState.App app : list) msg.append("\n• ").append(app.name);
            confirm("Freeze " + list.size() + " apps?", msg.toString(), "Freeze apps", () -> {
                IOptimizerShell current = shell;
                task("Freezing selected apps…", () -> {
                    List<String> failures = new ArrayList<>();
                    for (int i = 0; i < list.size(); i++) {
                        OptimizerState.App app = list.get(i);
                        try { state.apply(current, "app:" + app.pkg(), app.name, previous.get(i), "3"); }
                        catch (Exception e) { failures.add(app.name + " — " + readable(e)); }
                    }
                    return failures;
                }, failures -> {
                    int done = list.size() - failures.size();
                    if (!failures.isEmpty()) tell("Some apps could not be frozen", String.join("\n\n", failures));
                    announce(done + " of " + list.size() + " apps frozen");
                    appSelected.clear();
                    refreshApps(false);
                });
            });
        });
    }

    private boolean storageAllowed() {
        if (Build.VERSION.SDK_INT >= 30) return Environment.isExternalStorageManager();
        return checkSelfPermission(Manifest.permission.WRITE_EXTERNAL_STORAGE) == PackageManager.PERMISSION_GRANTED;
    }
    private void storagePermission() {
        if (Build.VERSION.SDK_INT >= 30)
            open(new Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION, AndroidTools.packageUri(getPackageName())),
                    Settings.ACTION_MANAGE_ALL_FILES_ACCESS_PERMISSION);
        else requestPermissions(new String[]{Manifest.permission.READ_EXTERNAL_STORAGE, Manifest.permission.WRITE_EXTERNAL_STORAGE}, LEGACY_STORAGE);
    }
    @Override public void onRequestPermissionsResult(int request, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(request, permissions, results);
        if (request == LEGACY_STORAGE && !destroyed) render(false);
    }
    private File folder() {
        String name;
        switch (cleanDir) {
            case "Screenshots": name = "Pictures" + File.separator + "Screenshots"; break;
            case "Movies": name = Environment.DIRECTORY_MOVIES; break;
            case "DCIM": name = Environment.DIRECTORY_DCIM; break;
            default: name = Environment.DIRECTORY_DOWNLOADS;
        }
        File shared = Environment.getExternalStorageDirectory();
        try { shared = shared.getCanonicalFile(); } catch (java.io.IOException ignored) { }
        return new File(shared, name);
    }
    private void showCleaner() {
        heading("Cleaner", "Preview shared files by folder and choose exactly what to delete.");
        LinearLayout area = card(body);
        String mode = duplicatesOnly ? " · Exact duplicates" : largeOnly ? " · 10 MB and larger" : "";
        cardText(area, "Scan location", cleanDir + mode);
        gap(area, 10);
        buttons(area, "Choose folder", () -> singles("Choose a folder", new String[]{"Downloads", "Screenshots", "Movies", "DCIM"},
                value -> { cleanDir = value; resetClean(); render(false); }),
                "Scan options", () -> singles("Scan options", new String[]{"All files", "Files 10 MB and larger", "Exact duplicates"},
                        choice -> {
                            largeOnly = choice.equals("Files 10 MB and larger");
                            duplicatesOnly = choice.equals("Exact duplicates");
                            resetClean();
                            render(false);
                        }));
        gap(area, 8);
        push(area, button(storageAllowed() ? "Scan files" : "Grant storage access", true,
                storageAllowed() ? this::scanFiles : this::storagePermission));

        if (cleanScan != null && storageAllowed()) {
            LinearLayout review = card(body);
            String hint = cleanScan.files.isEmpty() ? "No matching files found." : cleanScan.files.size() + " files in " + cleanDir;
            if (duplicatesOnly) hint += "\nVyperia keeps one copy of each matching file.";
            if (cleanScan.limited) hint += duplicatesOnly ? "\nScan limits were reached. Duplicate results are partial."
                    : "\nScan capped at " + Cleaner.LIMIT + " matches or 15,000 entries.";
            if (cleanScan.skipped > 0) hint += "\n" + cleanScan.skipped + " entries could not be read.";
            cardText(review, "Review files", hint);
            if (!cleanScan.files.isEmpty()) {
                gap(review, 11);
                EditText search = searchField("Search files by name", "Search files", fileQuery);
                push(review, search);
                gap(review, 9);
                LinearLayout results = column();
                push(review, results);
                search.addTextChangedListener(new TextWatcher() {
                    @Override public void beforeTextChanged(CharSequence value, int start, int count, int after) { }
                    @Override public void onTextChanged(CharSequence value, int start, int before, int count) {
                        fileQuery = value.toString();
                        fileOffset = 0;
                        drawFiles(results);
                    }
                    @Override public void afterTextChanged(Editable value) { }
                });
                drawFiles(results);
            }
        }
        LinearLayout cache = card(body);
        cardText(cache, "App caches", cacheOnly ? "Pick an app on the Apps tab and choose Clear app cache."
                : "Android’s storage settings show app usage. Cache-only cleanup in Vyperia needs a supported Android build and Shizuku.");
        gap(cache, 9);
        buttons(cache, cacheOnly ? "Browse apps" : "Storage settings",
                cacheOnly ? () -> go(1) : () -> settings(Settings.ACTION_INTERNAL_STORAGE_SETTINGS),
                "App settings", () -> settings(Settings.ACTION_APPLICATION_SETTINGS));
    }
    private void drawFiles(LinearLayout results) {
        results.removeAllViews();
        String key = fileQuery.trim().toLowerCase(Locale.ROOT);
        List<Cleaner.Entry> matches = new ArrayList<>();
        for (Cleaner.Entry file : cleanScan.files)
            if (key.isEmpty() || file.rel.toLowerCase(Locale.ROOT).contains(key)) matches.add(file);
        TextView amount = text(selectionLabel(), 13, accent, true);
        push(results, amount);
        gap(results, 7);
        int total = matches.size(), end = Math.min(total, fileOffset + 25);
        LinearLayout actions = row();
        weight(actions, button("Delete selected", true, this::deleteFiles));
        space(actions);
        TextView all = button("Select all shown", false, () -> {
            if (selected.isEmpty()) selected.addAll(matches.subList(fileOffset, end));
            else selected.clear();
            drawFiles(results);
        });
        all.setText(selected.isEmpty() ? "Select all shown" : "Clear selection");
        weight(actions, all);
        push(results, actions);
        if (total == 0) {
            gap(results, 8);
            push(results, text("No files match this search.", 13, muted, false));
            return;
        }
        for (int i = fileOffset; i < end; i++) {
            Cleaner.Entry item = matches.get(i);
            LinearLayout itemRow = row();
            LinearLayout data = column();
            TextView name = text(item.rel, 14, text, true);
            name.setMaxLines(3);
            push(data, name);
            gap(data, 3);
            push(data, text(AndroidTools.bytes(item.size), 12, muted, false));
            if (item.keep != null) {
                gap(data, 3);
                TextView keep = text("Keep " + item.keep.rel, 11, muted, false);
                keep.setMaxLines(2);
                push(data, keep);
            }
            weight(itemRow, data);
            CheckBox check = check(selected.contains(item), "Select " + item.file.getName());
            itemRow.addView(check);
            check.setOnCheckedChangeListener((v, on) -> {
                if (on) selected.add(item); else selected.remove(item);
                amount.setText(selectionLabel());
                all.setText(selected.isEmpty() ? "Select all shown" : "Clear selection");
            });
            itemRow.setOnClickListener(view -> check.setChecked(!check.isChecked()));
            gap(results, 5);
            push(results, itemRow);
        }
        if (total > 25) {
            gap(results, 7);
            push(results, text((fileOffset + 1) + "–" + end + " of " + total + " files", 12, muted, false));
            gap(results, 7);
            LinearLayout nav = row();
            if (fileOffset > 0) weight(nav, button("Previous", false, () -> { fileOffset -= 25; drawFiles(results); }));
            if (end < total) {
                if (fileOffset > 0) space(nav);
                weight(nav, button("Next", false, () -> { fileOffset += 25; drawFiles(results); }));
            }
            push(results, nav);
        }
    }
    private String selectionLabel() {
        long bytes = 0;
        for (Cleaner.Entry row : selected) bytes += row.size;
        return selected.size() + " selected  ·  " + AndroidTools.bytes(bytes);
    }
    private void resetClean() {
        cleanScan = null;
        scannedRoot = null;
        fileQuery = "";
        selected.clear();
        fileOffset = 0;
    }
    private void scanFiles() {
        File scan = folder();
        long minimum = largeOnly ? Cleaner.BIG : 0;
        boolean duplicates = duplicatesOnly;
        task("Scanning " + cleanDir + "…", () -> duplicates ? Cleaner.duplicates(scan) : Cleaner.inspect(scan, minimum), result -> {
            cleanScan = result;
            scannedRoot = scan;
            selected.clear();
            fileOffset = 0;
            render(false);
            announce(result.files.size() + " matching files");
        });
    }
    private void deleteFiles() {
        if (selected.isEmpty() || scannedRoot == null) { announce("Choose at least one file from the preview."); return; }
        List<Cleaner.Entry> picks = new ArrayList<>(selected);
        File reviewed = scannedRoot;
        StringBuilder preview = new StringBuilder(selectionLabel() + "\n\nAndroid will permanently delete these shared files.");
        for (int i = 0; i < Math.min(picks.size(), 12); i++) preview.append("\n• ").append(picks.get(i).rel);
        if (picks.size() > 12) preview.append("\n… and ").append(picks.size() - 12).append(" more");
        confirm("Delete selected files?", preview.toString(), "Delete", () ->
                task("Deleting reviewed files…", () -> Cleaner.delete(reviewed, picks), result -> {
                    resetClean();
                    render(false);
                    announce(result.count + " deleted  ·  " + AndroidTools.bytes(result.bytes) + " freed  ·  " + result.skipped + " skipped");
                }));
    }

    private void showTweaks() {
        heading("Tweaks", "Choose the settings you want to change. Recovery saves the previous values.");
        LinearLayout tabs = row();
        for (int i = 0; i < TOOLS.length; i++) {
            int choice = i;
            if (i > 0) space(tabs);
            TextView tab = button(TOOLS[i], toolTab == i, () -> openTool(choice));
            tab.setPadding(dp(2), dp(9), dp(2), dp(9));
            tab.setTextSize(12);
            weight(tabs, tab);
        }
        push(body, tabs);
        gap(body, 11);
        if (toolTab == 1) { tools.graphics(); return; }
        if (toolTab == 2) { tools.power(); return; }
        if (toolTab == 3) { tools.network(); return; }
        if (toolTab == 4) { tools.display(); return; }
        if (toolTab == ROOT) { rootTools.show(); return; }
        LinearLayout access = card(body);
        cardText(access, connected() ? "Shizuku connected" : "Shizuku required",
                "Vyperia saves the original value of each tweak in Recovery.");
        linkShizuku(access);
        LinearLayout motion = card(body);
        cardText(motion, "Animation speed", "Shorter animations can make navigation feel quicker.");
        String[] animationStates = new String[3];
        for (int i = 0; i < 3; i++) animationStates[i] = state.read(AndroidTools.ANIMATIONS[i]);
        for (int i = 0; i < AndroidTools.ANIMATIONS.length; i++) {
            int index = i;
            String key = AndroidTools.ANIMATIONS[i], label = AndroidTools.ANIMATION_NAMES[i];
            gap(motion, 9);
            push(motion, button(label + "  ·  " + scale(animationStates[i]), false, () ->
                    offerScales(label, animationStates[index], value -> oneOption(key, label, animationStates[index], value))));
        }
        gap(motion, 9);
        push(motion, button("Set all three", true, () -> offerScales("Set animation speeds",
                animationStates[0], value -> animationPreset(animationStates, value))));

        LinearLayout screen = card(body);
        String duration = state.read("screen_off_timeout");
        cardText(screen, "Screen timeout", timeoutLabel(duration));
        gap(screen, 9);
        push(screen, button("Change timeout", false, () -> {
            if (!needShell()) return;
            String[] names = {"15 seconds", "30 seconds", "1 minute", "2 minutes", "5 minutes", "10 minutes", "Custom seconds"};
            String[] values = {"15000", "30000", "60000", "120000", "300000", "600000"};
            singles("Screen timeout", names, choice -> {
                if (choice.equals("Custom seconds")) {
                    String seconds = duration.matches("[0-9]{1,10}") ? Long.toString(Long.parseLong(duration) / 1000) : "60";
                    enterNumber("Custom screen timeout", "Seconds", seconds, true,
                            input -> Long.toString(1000L * DeviceOptions.integer(input, 1, Integer.MAX_VALUE / 1000,
                                    "Enter a whole number from 1 to 2147483 seconds.")),
                            value -> oneOption("screen_off_timeout", "Screen timeout", duration, value));
                    return;
                }
                int index = java.util.Arrays.asList(names).indexOf(choice);
                oneOption("screen_off_timeout", "Screen timeout", duration, values[index]);
            });
        }));

        LinearLayout power = card(body);
        String saver = state.read("battery_saver");
        cardText(power, "Battery saver", saver.equals("1") ? "On" : "Off");
        gap(power, 9);
        buttons(power, saver.equals("1") ? "Turn off" : "Turn on",
                () -> oneOption("battery_saver", "Battery saver", saver, saver.equals("1") ? "0" : "1"),
                "Android settings", () -> settings(Settings.ACTION_BATTERY_SAVER_SETTINGS));
    }
    private static String scale(String value) { return "null".equals(value) ? "Android default" : value + "×"; }
    private static String timeoutLabel(String value) {
        try {
            long seconds = Long.parseLong(value) / 1000;
            return seconds % 60 == 0 ? seconds / 60 + " min" : seconds + " sec";
        } catch (NumberFormatException e) { return "Android default"; }
    }
    private void offerScales(String label, String current, java.util.function.Consumer<String> change) {
        if (!needShell()) return;
        singles(label, new String[]{"Off", "0.25×", "0.5×", "1×", "1.5×", "2×", "Custom multiplier"}, pick -> {
            if (!pick.equals("Custom multiplier")) {
                change.accept(pick.equals("Off") ? "0" : pick.substring(0, pick.length() - 1));
                return;
            }
            enterNumber(label, "Animation multiplier (0 to 20)", current.equals("null") ? "1" : current, false, input -> {
                String error = "Enter a multiplier from 0 to 20.";
                String number = DeviceOptions.plain(DeviceOptions.decimal(input, error));
                if (!DeviceOptions.number(number, 0, 20)) throw new IllegalArgumentException(error);
                return number;
            }, change);
        });
    }
    private void oneOption(String key, String label, String expected, String value) {
        if (!needShell()) return;
        String result = key.equals("battery_saver") ? (value.equals("1") ? "On" : "Off")
                : key.equals("screen_off_timeout") ? timeoutLabel(value)
                : Arrays.asList(AndroidTools.ANIMATIONS).contains(key) ? scale(value) : DeviceOptions.description(key, value);
        confirm("Change " + label.toLowerCase(Locale.ROOT) + "?", label + " · " + result + "\nThe original value is saved in Recovery.",
                "Apply", () -> {
            IOptimizerShell current = shell;
            task("Applying " + label + "…", () -> state.apply(current, key, label, expected, value),
                    done -> { render(false); announce(done.isEmpty() ? "Already set" : "Saved · " + label); });
        });
    }
    private void animationPreset(String[] expected, String value) {
        confirm("Set all animation speeds?", "Apply " + scale(value) + " to window, transition, and animator scales.\n"
                + "The original values are saved in Recovery.", "Apply", () -> {
            IOptimizerShell current = shell;
            task("Applying animation speeds…", () -> {
                List<String> failures = new ArrayList<>();
                for (int i = 0; i < 3; i++) {
                    try { state.apply(current, AndroidTools.ANIMATIONS[i], AndroidTools.ANIMATION_NAMES[i], expected[i], value); }
                    catch (Exception e) { failures.add(AndroidTools.ANIMATION_NAMES[i] + " — " + readable(e)); }
                }
                return failures;
            }, failures -> {
                render(false);
                if (!failures.isEmpty()) tell("Some values could not change", String.join("\n", failures));
                announce((3 - failures.size()) + " of 3 animation settings set");
            });
        });
    }
    boolean needShell() {
        if (connected()) return true;
        announce("Connect Shizuku to make this change.");
        return false;
    }
    private void showRecovery() {
        heading("Recovery", "Restore the app state or system setting saved before Vyperia changed it.");
        LinearLayout kernel = card(body);
        cardText(kernel, "Kernel settings", "Each changed root control has a Restore button for the current boot.");
        gap(kernel, 9);
        push(kernel, button("Open root controls", false, () -> openTool(ROOT)));
        List<OptimizerState.Backup> rows;
        try { rows = state.backups(); }
        catch (RuntimeException e) { cardText(card(body), "Recovery is unavailable", readable(e)); return; }
        if (rows.isEmpty()) { cardText(card(body), "No backups yet", "Backups will appear here after you apply a tweak or change an app’s state."); return; }
        if (!connected()) linkShizuku(card(body));
        for (OptimizerState.Backup backup : rows) {
            LinearLayout box = card(body);
            cardText(box, backup.label, "Original: " + describe(backup.key, backup.original)
                    + "  ·  Last change: " + describe(backup.key, backup.pending == null ? backup.last : backup.pending));
            gap(box, 9);
            buttons(box, "Restore", () -> {
                if (!needShell()) return;
                confirm("Restore " + backup.label + "?", "Restore the original value: " + describe(backup.key, backup.original),
                        "Restore", () -> {
                    IOptimizerShell current = shell;
                    task("Restoring…", () -> { state.restore(current, backup); return backup.label; }, label -> {
                        apps = null; appSelected.clear(); render(false); announce("Restored · " + label);
                    });
                });
            }, "Forget backup", () -> confirm("Forget this backup?", "This keeps the current Android setting and removes the saved original value.",
                    "Forget", () -> task("Removing backup…", () -> { state.forget(backup.key); return backup.label; },
                            label -> { render(false); announce("Removed backup · " + label); })));
        }
    }
    private static String describe(String key, String value) {
        if (key.startsWith("app:")) {
            switch (value) {
                case "1": return "Enabled";
                case "2": return "Disabled";
                case "3": return "Disabled by user";
                case "4": return "Disabled until first use";
                default: return "Android default";
            }
        }
        if (key.equals("screen_off_timeout")) return timeoutLabel(value);
        if (key.equals("battery_saver")) return value.equals("1") ? "On" : "Off";
        if (Arrays.asList(AndroidTools.ANIMATIONS).contains(key)) return scale(value);
        return DeviceOptions.description(key, value);
    }
    private void showSettings() {
        heading("Settings", "Choose how Vyperia looks and manage permissions and updates.");
        LinearLayout look = card(body);
        cardText(look, "Appearance", (light ? "Light" : "Dark") + " theme  ·  " + prefs.getString("accent", "Purple"));
        gap(look, 9);
        buttons(look, "Switch to " + (light ? "dark" : "light"), () -> {
            prefs.edit().putBoolean("light", !light).apply();
            recreate();
        }, "Accent color", () -> singles("Accent color", new String[]{"Purple", "Mint", "Blue", "Rose"},
                choice -> { prefs.edit().putString("accent", choice).apply(); palette(); render(false); }));
        LinearLayout links = card(body);
        cardText(links, "Permissions", "Grant each permission in Android as needed.");
        gap(links, 5);
        linkShizuku(links);
        gap(links, 8);
        buttons(links, storageAllowed() ? "Storage settings" : "Storage access",
                storageAllowed() ? () -> settings(Settings.ACTION_INTERNAL_STORAGE_SETTINGS) : this::storagePermission,
                "Usage access", () -> settings(Settings.ACTION_USAGE_ACCESS_SETTINGS));

        LinearLayout updates = card(body);
        cardText(updates, "Updates", "Installed v" + version());
        gap(updates, 9);
        buttons(updates, "Check for update", () -> task("Checking GitLab…", AndroidTools::releaseTag, latest -> {
            if (latest == null) announce("GitLab has no published Android APK.");
            else if (AndroidTools.newer(latest.version, version())) confirm("Update v" + latest.version + " available",
                    "Open GitLab to download the latest APK.", "Download APK", () -> url(latest.download));
            else announce("You have the latest Android release (v" + latest.version + ").");
        }), "Release notes", () -> url(AndroidTools.RELEASE));
        gap(updates, 8);
        push(updates, button("Source code on GitLab", false, () -> url(AndroidTools.PROJECT)));
        gap(updates, 8);
        push(updates, button("Open source notices", false, () -> task("Reading notices…", () -> {
            try (java.io.InputStream input = getAssets().open("Shizuku-LICENSE.txt");
                 java.io.ByteArrayOutputStream out = new java.io.ByteArrayOutputStream()) {
                byte[] bytes = new byte[2048];
                int count;
                while ((count = input.read(bytes)) != -1) out.write(bytes, 0, count);
                return new String(out.toByteArray(), java.nio.charset.StandardCharsets.UTF_8);
            }
        }, notice -> tell("Shizuku API", notice))));
    }

    void settings(String action) { open(new Intent(action), Settings.ACTION_SETTINGS); }
    private void url(String link) { open(new Intent(Intent.ACTION_VIEW, Uri.parse(link)), null); }
    private void openAppOrSite(String pkg, String fallback) {
        Intent launch = getPackageManager().getLaunchIntentForPackage(pkg);
        if (launch == null) url(fallback);
        else open(launch, null);
    }
    void open(Intent intent, String fallback) {
        try { startActivity(intent); }
        catch (ActivityNotFoundException | SecurityException e) {
            if (fallback != null) open(new Intent(fallback), null);
            else announce("Android does not have an app for this action.");
        }
    }
    static void require(String message) { if (!message.isEmpty()) throw new IllegalStateException(message); }
    private static String readable(Exception e) {
        String msg = e.getMessage();
        if (msg == null || msg.trim().isEmpty()) return "Android could not complete the operation.";
        return msg.length() > 700 ? msg.substring(0, 700) + "…" : msg;
    }
    private void error(Exception e) { tell("Could not complete the action", readable(e)); }
    void tell(String title, String message) {
        if (!destroyed) new AlertDialog.Builder(this).setTitle(title).setMessage(message)
                .setPositiveButton("Close", null).show();
    }
    void confirm(String title, String msg, String yes, Runnable run) {
        if (!destroyed) new AlertDialog.Builder(this).setTitle(title).setMessage(msg)
                .setNegativeButton("Cancel", null).setPositiveButton(yes, (dialog, id) -> run.run()).show();
    }
    void singles(String title, String[] items, java.util.function.Consumer<String> act) {
        new AlertDialog.Builder(this).setTitle(title).setItems(items, (dialog, row) -> act.accept(items[row]))
                .setNegativeButton("Cancel", null).show();
    }
    void enterNumber(String title, String label, String value, boolean whole,
                     java.util.function.Function<String, String> parse, java.util.function.Consumer<String> change) {
        LinearLayout form = column();
        form.setPadding(dp(22), dp(10), dp(22), dp(4));
        push(form, text(label, 13, muted, false));
        gap(form, 8);
        EditText field = searchField(label, label, value);
        field.setInputType(android.text.InputType.TYPE_CLASS_NUMBER | (whole ? 0 : android.text.InputType.TYPE_NUMBER_FLAG_DECIMAL));
        field.setSelectAllOnFocus(true);
        push(form, field);
        AlertDialog dialog = new AlertDialog.Builder(this).setTitle(title).setView(form)
                .setNegativeButton("Cancel", null).setPositiveButton("Review", null).show();
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(view -> {
            String result;
            try { result = parse.apply(field.getText().toString()); }
            catch (IllegalArgumentException e) { field.setError(e.getMessage()); return; }
            dialog.dismiss();
            change.accept(result);
        });
    }
    static void add(List<String> labels, List<Runnable> runs, String title, Runnable run) {
        labels.add(title); runs.add(run);
    }
    void choose(String title, String info, List<String> labels, List<Runnable> runs) {
        LinearLayout card = column();
        card.setPadding(dp(22), dp(12), dp(22), dp(7));
        push(card, text(info, 13, muted, false));
        gap(card, 10);
        ScrollView scroller = new ScrollView(this);
        scroller.addView(card);
        AlertDialog dialog = new AlertDialog.Builder(this).setTitle(title).setView(scroller).setNegativeButton("Close", null).create();
        for (int i = 0; i < labels.size(); i++) {
            Runnable action = runs.get(i);
            push(card, button(labels.get(i), false, () -> { dialog.dismiss(); action.run(); }));
            gap(card, 6);
        }
        dialog.show();
    }
    <T> void task(String label, Callable<T> call, java.util.function.Consumer<T> done) {
        if (busy || destroyed) return;
        busy = true;
        announce(label);
        worker.execute(() -> {
            try {
                T result = call.call();
                main.post(() -> {
                    if (destroyed) return;
                    busy = false;
                    try { done.accept(result); }
                    catch (RuntimeException e) { error(e); }
                });
            } catch (Exception e) {
                main.post(() -> {
                    if (destroyed) return;
                    busy = false;
                    announce("Action failed");
                    error(e);
                });
            }
        });
    }

    private final class Icon extends View {
        private final String name;
        private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
        Icon(String name, int color) {
            super(MainActivity.this);
            this.name = name;
            paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeWidth(1.65f);
            paint.setStrokeJoin(Paint.Join.ROUND);
            paint.setStrokeCap(Paint.Cap.ROUND);
            paint.setColor(color);
        }
        @Override protected void onDraw(Canvas canvas) {
            super.onDraw(canvas);
            float s = Math.min(getWidth(), getHeight()) / ("settings".equals(name) ? 48f : 26f);
            canvas.save();
            canvas.translate(getWidth() / 2f - s * 12, getHeight() / 2f - s * 12);
            canvas.scale(s, s);
            switch (name) {
                case "home":
                    draw(canvas, 3,11, 12,4, 21,11, 19,11, 19,20, 5,20, 5,11);
                    draw(canvas, 10,20, 10,14, 14,14, 14,20);
                    break;
                case "apps":
                    for (int x : new int[]{4, 13}) for (int y : new int[]{4, 13})
                        canvas.drawRoundRect(new RectF(x,y,x+7,y+7), 1.5f, 1.5f, paint);
                    break;
                case "clean":
                    draw(canvas, 15,3, 18,6, 12,12, 9,9, 15,3);
                    draw(canvas, 9,9, 4,11, 3,18, 10,21, 12,12);
                    draw(canvas, 6,14, 5,17);
                    break;
                case "tune":
                    for (int y : new int[]{5,12,19}) {
                        int x = y == 12 ? 8 : 15;
                        draw(canvas, 3,y, x-2,y);
                        draw(canvas, x+2,y, 21,y);
                        draw(canvas, x,y-3, x,y+3);
                    }
                    break;
                case "shield":
                    draw(canvas, 12,3, 20,6, 20,12, 18,16, 12,21, 6,16, 4,12, 4,6, 12,3);
                    draw(canvas, 8,12, 11,15, 16,9);
                    break;
                default:
                    canvas.drawCircle(12, 12, 6.8f, paint);
                    canvas.drawCircle(12, 12, 2.3f, paint);
                    for (int i = 0; i < 8; i++) {
                        canvas.save();
                        canvas.rotate(i * 45, 12, 12);
                        draw(canvas, 12,2, 12,5);
                        canvas.restore();
                    }
            }
            canvas.restore();
        }
        private void draw(Canvas canvas, float... pts) {
            android.graphics.Path path = new android.graphics.Path();
            path.moveTo(pts[0], pts[1]);
            for (int i = 2; i < pts.length; i += 2) path.lineTo(pts[i], pts[i+1]);
            canvas.drawPath(path, paint);
        }
    }
}
