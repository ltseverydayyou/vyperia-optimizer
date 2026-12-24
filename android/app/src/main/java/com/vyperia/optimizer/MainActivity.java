package com.vyperia.optimizer;

import android.Manifest;
import android.app.Activity;
import android.app.ActivityManager;
import android.app.AlertDialog;
import android.app.usage.StorageStats;
import android.content.ActivityNotFoundException;
import android.content.Intent;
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

public final class MainActivity extends Activity {
    private static final int LEGACY_STORAGE = 302;
    private static final String[] TABS = {"Overview", "Apps", "Cleaner", "Tweaks", "Recovery"};
    private static final String[] ICONS = {"home", "apps", "clean", "tune", "shield"};
    private static final String[] FILTERS = {"User", "System", "Disabled", "All", "Games", "Debloat", "Unused"};
    private static final int UNUSED = 6;
    private static final String[] TOOLS = {"General", "Graphics", "Battery", "Network", "Display", "Root", "Developer", "Android"};
    private static final int[][] TOOL_ROWS = {{0, 1, 2, 3}, {4, 6, 7, 5}};
    private static final int ROOT = 5;
    private static final int DEVELOPER = 6;
    private static final int ANDROID = 7;
    private static final int CORNER = 10;
    private static final String[] TOOL_DESCRIPTIONS = {
            "Profiles & system", "Games & frame rate", "Power & charging", "Connectivity & latency",
            "Scaling & refresh", "Kernel & hardware", "Developer tools", "System utilities"};
    private static final String[] TOOL_ICONS = {"tune", "game", "battery", "wifi", "display", "chip", "code", "apps"};
    private final Handler main = new Handler(Looper.getMainLooper());
    private final ExecutorService worker = Executors.newSingleThreadExecutor();
    private final Set<Cleaner.Entry> selected = new LinkedHashSet<>();
    private final Set<OptimizerState.App> appSelected = new LinkedHashSet<>();
    private SharedPreferences prefs;
    OptimizerState state;
    private TweakTools tools;
    private RootTools rootTools;
    private SystemTools systemTools;
    private ShizukuAccess access;
    private ShizukuDownloads downloads;
    private AppIcons appIcons;
    private Appearance appearance;
    IOptimizerShell shell;
    private boolean cacheOnly, busy, destroyed;
    private int page, lastPage, filter, appOffset, fileOffset, toolTab;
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
    private boolean animateNext = true;
    private boolean showToolPicker = true;


    @Override public void onCreate(Bundle saved) {
        prefs = getSharedPreferences("options", MODE_PRIVATE);
        palette();
        setTheme(appearance.light ? R.style.OptimizerLight : R.style.OptimizerDark);
        super.onCreate(saved);
        state = new OptimizerState(getApplicationContext());
        appIcons = new AppIcons(this);
        tools = new TweakTools(this);
        rootTools = new RootTools(this);
        systemTools = new SystemTools(this);
        access = new ShizukuAccess(this, main, prefs, this::accessChanged, this::openShizuku, this::announce);
        downloads = new ShizukuDownloads(this);
        if (saved != null) {
            page = saved.getInt("page");
            lastPage = saved.getInt("lastPage");
            toolTab = saved.getInt("toolTab");
            showToolPicker = saved.getBoolean("toolPicker", true);
            graphicsQuery = saved.getString("graphicsQuery", "");
            onlyGames = saved.getBoolean("onlyGames", true);
            filter = saved.getInt("filter");
            query = saved.getString("query", "");
            cleanDir = saved.getString("folder", "Downloads");
            fileQuery = saved.getString("fileQuery", "");
            largeOnly = saved.getBoolean("large");
            duplicatesOnly = saved.getBoolean("duplicates");
        }
        render(true);
        access.start();
    }
    @Override protected void onSaveInstanceState(Bundle out) {
        out.putInt("page", page);
        out.putInt("lastPage", lastPage);
        out.putInt("toolTab", toolTab);
        out.putBoolean("toolPicker", showToolPicker);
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
        access.resume();
        if (!busy && !destroyed && body != null) {
            if (page == 0 || page == 2 || page == 3 || page == 5) render(false);
            if (page == 1) refreshApps();
            else loadTool();
        }
        downloads.resume();
    }

    @Override protected void onStop() {
        access.stop();
        downloads.pause();
        super.onStop();
    }
    @Override public void onConfigurationChanged(android.content.res.Configuration config) {
        super.onConfigurationChanged(config);
        if (!busy && !destroyed && body != null) render(false);
    }
    @Override protected void onDestroy() {
        destroyed = true;
        access.close();
        downloads.close();
        if (appIcons != null) appIcons.close();
        main.removeCallbacksAndMessages(null);
        worker.shutdown();
        super.onDestroy();
    }

    private void palette() {
        appearance = Appearance.load(prefs);
        light = appearance.light;
        bg = appearance.theme.bg;
        panel = appearance.panel;
        raised = appearance.raised;
        text = appearance.text;
        muted = appearance.muted;
        line = appearance.line;
        accent = appearance.accent;
        accentInk = appearance.accentInk;
        accentSoft = appearance.accentSoft;
    }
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
        v.setTypeface(Typeface.create(bold ? "sans-serif-medium" : "sans-serif", Typeface.NORMAL));
        v.setLineSpacing(dp(2), 1f);
        return v;
    }
    private GradientDrawable fill(int color, int radius, int border) {
        GradientDrawable v = new GradientDrawable();
        v.setColor(color);
        v.setCornerRadius(dp(radius));
        if (border != 0) v.setStroke(dp(1), border);
        return v;
    }
    private GradientDrawable surface(int start, int end, int radius, int border) {
        GradientDrawable d = new GradientDrawable(GradientDrawable.Orientation.TL_BR, new int[]{start, end});
        d.setCornerRadius(dp(radius));
        if (border != 0) d.setStroke(dp(1), border);
        return d;
    }
    private GradientDrawable sheet(int color, int top, int bottom, int border) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(color);
        d.setCornerRadii(new float[]{dp(top),dp(top),dp(top),dp(top),
                dp(bottom),dp(bottom),dp(bottom),dp(bottom)});
        if (border != 0) d.setStroke(dp(1), border);
        return d;
    }
    private Drawable surfaceTouch(int start, int end, int radius, int border) {
        return new RippleDrawable(ColorStateList.valueOf(light ? 0x18000000 : 0x26FFFFFF),
                surface(start, end, radius, border), null);
    }
    private void pressMotion(View view, float heldScale) {
        view.setOnTouchListener((v, event) -> {
            if (!motion()) return false;
            switch (event.getActionMasked()) {
                case android.view.MotionEvent.ACTION_DOWN:
                    v.animate().cancel();
                    v.animate().scaleX(heldScale).scaleY(heldScale).setDuration(80).start();
                    break;
                case android.view.MotionEvent.ACTION_CANCEL:
                case android.view.MotionEvent.ACTION_UP:
                    v.animate().cancel();
                    v.animate().scaleX(1f).scaleY(1f).setDuration(180)
                            .setInterpolator(new android.view.animation.OvershootInterpolator(1.05f)).start();
                    break;
            }
            return false;
        });
    }
    private boolean motion() {
        return prefs.getBoolean("interface_motion", true) && android.animation.ValueAnimator.areAnimatorsEnabled();
    }
    private void enterMotion(View view, float distance, long duration) {
        if (!motion()) return;
        view.animate().cancel();
        view.setAlpha(0f);
        view.setTranslationY(dp(distance));
        view.animate().alpha(1f).translationY(0f).setDuration(duration)
                .setInterpolator(new android.view.animation.DecelerateInterpolator(1.7f)).start();
    }
    private TextView overline(String label) {
        TextView v = text(label, 10, accent, true);
        v.setLetterSpacing(.15f);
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
        view.setMinHeight(dp(48));
        view.setBackground(touch(primary ? appearance.theme.accent : raised, primary ? 24 : 9, primary ? 0 : line));
        pressMotion(view, .965f);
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
        card.setPadding(dp(16), dp(16), dp(16), dp(16));
        card.setBackground(sheet(panel, 19, 19, 0));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(-1, -2);
        lp.bottomMargin = dp(12);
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
        search.setBackground(fill(raised, 24, 0));
        return search;
    }
    private void heading(String title, String desc) {
        LinearLayout titleRow = row();
        View lineMark = new View(this);
        lineMark.setBackground(fill(accent, 2, 0));
        titleRow.addView(lineMark, new LinearLayout.LayoutParams(dp(3), dp(28)));
        space(titleRow);
        TextView heading = text(title, 34, text, true);
        heading.setTypeface(Typeface.create("sans-serif-light", Typeface.NORMAL));
        heading.setLetterSpacing(-.045f);
        if (Build.VERSION.SDK_INT >= 28) heading.setAccessibilityHeading(true);
        weight(titleRow, heading);
        push(body, titleRow);
        if (desc != null && !desc.isEmpty()) {
            gap(body, 5);
            push(body, text(desc, 14, muted, false));
        }
        gap(body, 19);
    }

    void cardText(LinearLayout card, String title, String desc) {
        LinearLayout header = row();
        Icon emblem = new Icon(sectionIcon(title), accent);
        emblem.setBackground(fill(accentSoft, 9, 0));
        header.addView(emblem, new LinearLayout.LayoutParams(dp(31), dp(31)));
        space(header);
        weight(header, text(title, 17, text, true));
        push(card, header);
        if (desc != null && !desc.isEmpty()) {
            gap(card, 5);
            push(card, text(desc, 13, muted, false));
        }
    }

    private String sectionIcon(String title) {
        String key = title.toLowerCase(Locale.ROOT);
        if (key.contains("battery") || key.contains("power") || key.contains("charg")) return "battery";
        if (key.contains("graphics") || key.contains("frame") || key.contains("game")) return "game";
        if (key.contains("network") || key.contains("dns") || key.contains("wifi") || key.contains("latency")) return "wifi";
        if (key.contains("cpu") || key.contains("gpu") || key.contains("kernel")) return "chip";
        if (key.contains("storage") || key.contains("disk") || key.contains("clean")) return "storage";
        if (key.contains("memory") || key.contains("zram") || key.contains("reclaim")) return "memory";
        if (key.contains("therm") || key.contains("cool")) return "thermal";
        if (key.contains("backup") || key.contains("recover") || key.contains("safe")) return "shield";
        if (key.contains("display") || key.contains("resolution") || key.contains("refresh")) return "display";
        if (key.contains("benchmark") || key.contains("measure") || key.contains("monitor")) return "home";
        if (key.contains("root") || key.contains("shizuku") || key.contains("permission")) return "key";
        if (key.contains("app") || key.contains("package")) return "apps";
        if (key.contains("compile") || key.contains("develop")) return "code";
        return "tune";
    }
    void control(LinearLayout parent, String title, String desc, String value, Runnable action) {
        LinearLayout item = row();
        item.setPadding(dp(13), dp(12), dp(11), dp(12));
        item.setMinimumHeight(dp(48));
        item.setBackground(touch(raised, 7, 0));
        pressMotion(item, .985f);
        LinearLayout labels = column();
        push(labels, text(title, 14, text, true));
        if (desc != null && !desc.isEmpty()) {
            gap(labels, 4);
            push(labels, text(desc, 12, muted, false));
        }
        weight(item, labels);
        if (value != null) {
            space(item);
            TextView current = text(value, 12, Appearance.legible(accent, accentSoft), true);
            current.setPadding(dp(8), dp(5), dp(8), dp(5));
            current.setBackground(fill(accentSoft, 22, 0));
            current.setMaxWidth(dp(110));
            current.setGravity(Gravity.END);
            item.addView(current);
        }
        space(item);
        item.addView(new Icon("right", muted), new LinearLayout.LayoutParams(dp(15), dp(18)));
        item.setContentDescription(title + (value == null ? "" : ", " + value) + (desc == null ? "" : ". " + desc));
        item.setFocusable(true);
        item.setOnClickListener(v -> { if (!busy) action.run(); });
        push(parent, item);
    }
    void render(boolean reset) {
        if (destroyed) return;
        int y = reset || scroll == null ? 0 : scroll.getScrollY();
        downloads.detach();
        root = column();
        root.setBackgroundColor(bg);
        bar = null;
        if (Build.VERSION.SDK_INT >= 30) {
            getWindow().setDecorFitsSystemWindows(false);
            WindowInsetsController controls = getWindow().getDecorView().getWindowInsetsController();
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
        top.setPadding(dp(18), dp(8), dp(18), dp(8));
        ImageView mark = new ImageView(this);
        mark.setImageResource(R.drawable.ic_vyperia);
        mark.setBackground(fill(accentSoft, 13, 0));
        top.addView(mark, new LinearLayout.LayoutParams(dp(38), dp(38)));
        space(top);
        LinearLayout identity = column();
        TextView brand = text("Vyperia", 22, text, true);
        brand.setLetterSpacing(-.04f);
        push(identity, brand);
        TextView edition = text("OPTIMIZER     " + version(), 9, muted, true);
        edition.setLetterSpacing(.10f);
        push(identity, edition);
        weight(top, identity);
        Icon settings = new Icon(page == 5 ? "back" : "settings", accent);
        settings.setBackground(touch(raised, 24, 0));
        pressMotion(settings, .91f);
        settings.setContentDescription(page == 5 ? "Back from settings" : "Settings");
        settings.setFocusable(true);
        settings.setOnClickListener(v -> go(page == 5 ? lastPage : 5));
        top.addView(settings, new LinearLayout.LayoutParams(dp(46), dp(46)));
        push(root, top);
        rule(root);
        scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        scroll.setClipToPadding(false);
        scroll.setVerticalScrollBarEnabled(false);
        body = column();
        body.setPadding(dp(18), dp(19), dp(18), dp(15));
        int width = getResources().getConfiguration().screenWidthDp > 720 ? dp(720) : -1;
        scroll.addView(body, new ScrollView.LayoutParams(width, -2, Gravity.CENTER_HORIZONTAL));
        root.addView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        status = text(message, 12, accent, false);
        status.setMaxLines(2);
        status.setPadding(dp(18), dp(8), dp(18), dp(8));
        status.setBackground(sheet(accentSoft, 13, 3, 0));
        status.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        status.setVisibility(message.isEmpty() ? View.GONE : View.VISIBLE);
        push(root, status);

        bar = row();
        bar.setBackground(fill(panel, 32, line));
        bar.setPadding(dp(5), dp(5), dp(5), dp(5));
        for (int i = 0; i < TABS.length; i++) {
            int dest = i;
            boolean active = page == i;
            LinearLayout cell = column();
            cell.setGravity(Gravity.CENTER);
            cell.setPadding(0, dp(6), 0, dp(6));
            cell.setBackground(touch(Color.TRANSPARENT, 24, 0));
            pressMotion(cell, .94f);
            cell.setMinimumHeight(dp(51));
            Icon icon = new Icon(ICONS[i], active ? accentInk : muted);
            if (active) icon.setBackground(fill(appearance.theme.accent, 17, 0));
            cell.addView(icon, new LinearLayout.LayoutParams(dp(47), dp(30)));
            if (active && animateNext && motion()) {
                icon.setScaleX(.7f);
                icon.setScaleY(.7f);
                icon.animate().scaleX(1f).scaleY(1f).setDuration(230)
                        .setInterpolator(new android.view.animation.OvershootInterpolator(1.1f)).start();
            }
            gap(cell, 4);
            push(cell, centered(TABS[i], active ? Appearance.legible(accent, accentSoft) : muted, active));
            cell.setSelected(active);
            cell.setContentDescription(TABS[i]);
            cell.setFocusable(true);
            cell.setOnClickListener(v -> go(dest));
            LinearLayout.LayoutParams slot = new LinearLayout.LayoutParams(0, -2, 1);
            slot.setMarginStart(dp(2));
            slot.setMarginEnd(dp(2));
            bar.addView(cell, slot);
        }
        LinearLayout.LayoutParams navParams = new LinearLayout.LayoutParams(-1, -2);
        navParams.setMargins(dp(10), dp(7), dp(10), dp(7));
        root.addView(bar, navParams);
        switch (page) {
            case 1: showApps(); break;
            case 2: showCleaner(); break;
            case 3: showTweaks(); break;
            case 4: showRecovery(); break;
            case 5: showSettings(); break;
            default: showOverview();
        }
        ScrollView current = scroll;
        if (y != 0) current.post(() -> current.scrollTo(0, y));
        if (animateNext && motion()) {
            int stagger = 0;
            // Only initial visible content is animated; no per-row animation in long tool lists.
            for (int i = 0; i < body.getChildCount() && stagger < 5; i++) {
                View child = body.getChildAt(i);
                if (!(child instanceof LinearLayout) && !(child instanceof TextView)) continue;
                child.setAlpha(0f);
                child.setTranslationY(dp(10));
                child.animate().alpha(1f).translationY(0f).setDuration(245).setStartDelay(stagger++ * 35L)
                        .setInterpolator(new android.view.animation.DecelerateInterpolator(1.7f)).start();
            }
        }
        animateNext = false;
        root.requestApplyInsets();
    }
    private void rule(LinearLayout parent) {
        View divider = new View(this);
        divider.setBackgroundColor(line);
        parent.addView(divider, new LinearLayout.LayoutParams(-1, dp(1)));
    }

    private TextView centered(String label, int ink, boolean bold) {
        TextView tv = text(label, 10, ink, bold);
        tv.setGravity(Gravity.CENTER);
        tv.setMaxLines(1);
        return tv;
    }
    private void go(int dest) {
        if (busy || dest == page) return;
        if (dest == 5) lastPage = page;
        page = dest;
        animateNext = true;
        message = "";
        render(true);
        if (page == 1 && apps == null) refreshApps();
        else loadTool();
    }

    private void openTool(int choice) {
        if (busy) return;
        toolTab = choice;
        showToolPicker = false;
        animateNext = true;
        if (page != 3) { go(3); return; }
        message = "";
        render(true);
        loadTool();
    }

    private void loadTool() {
        if (page != 3) return;
        if (toolTab == 1 && apps == null && connected()) refreshApps(false);
        if (toolTab == ROOT) rootTools.resume();
    }
    void announce(String msg) {
        message = msg;
        if (status != null) {
            status.setText(msg);
            status.setVisibility(msg.isEmpty() ? View.GONE : View.VISIBLE);
        }
    }
    private void accessChanged() {
        if (destroyed) return;
        IOptimizerShell current = access.service();
        if (shell != current) {
            shell = current;
            cacheOnly = false;
            device = new JSONObject();
            if (current != null) worker.execute(() -> readCapabilities(current));
        }
        render(false);
        if (!busy && page == 3 && toolTab == 1 && current != null && apps == null) refreshApps(false);
    }

    private void readCapabilities(IOptimizerShell current) {
        boolean cache = false;
        JSONObject info = new JSONObject();
        try { cache = current.cacheAvailable(); } catch (Exception ignored) { }
        try { info = new JSONObject(current.deviceInfo()); } catch (Exception ignored) { }
        boolean canClean = cache;
        JSONObject details = info;
        main.post(() -> {
            if (destroyed || shell != current) return;
            cacheOnly = canClean;
            device = details;
            if (page == 3 || page == 1) render(false);
        });
    }

    private void connect() { access.connect(); }

    void openShizuku() { openAppOrSite(ShizukuAccess.PKG, ShizukuAccess.GUIDE); }

    boolean connected() { return shell != null && shell.asBinder().isBinderAlive(); }

    void linkShizuku(LinearLayout card) {
        ShizukuAccess.Status state = access.status();
        if (state == ShizukuAccess.Status.CONNECTED) return;
        gap(card, 10);
        TextView action = button(state.action, true, this::connect);
        action.setEnabled(state != ShizukuAccess.Status.CONNECTING);
        push(card, action);
    }

    private String version() {
        try { return getPackageManager().getPackageInfo(getPackageName(), 0).versionName; }
        catch (PackageManager.NameNotFoundException e) { return "Unknown"; }
    }

    private void accessCard(LinearLayout card, boolean overview) {
        LinearLayout header = row();
        weight(header, text("Shizuku", 17, text, true));
        ShizukuAccess.Status state = access.status();
        int statusInk = state == ShizukuAccess.Status.CONNECTED
                ? Appearance.legible(light ? 0xFF286A49 : 0xFF82D9A2, panel) : muted;
        View dot = new View(this);
        dot.setBackground(fill(statusInk, 3, 0));
        header.addView(dot, new LinearLayout.LayoutParams(dp(6), dp(6)));
        space(header);
        header.addView(text(state.label, 12, statusInk, true));
        push(card, header);
        linkShizuku(card);
        downloads.show(card, overview);
        if (!overview && !access.paused()) {
            gap(card, 8);
            push(card, button("Pause auto-connect", false, () -> access.pause()));
        }
    }

    private void showOverview() {
        heading("Overview", AndroidTools.device() + "  \u00b7  Android " + Build.VERSION.RELEASE);
        StatFs disk = new StatFs(Environment.getDataDirectory().getAbsolutePath());
        long total = disk.getTotalBytes(), free = disk.getAvailableBytes();
        ActivityManager.MemoryInfo ram = new ActivityManager.MemoryInfo();
        getSystemService(ActivityManager.class).getMemoryInfo(ram);
        BatteryManager battery = getSystemService(BatteryManager.class);
        int percent = battery.getIntProperty(BatteryManager.BATTERY_PROPERTY_CAPACITY);
        PowerManager power = getSystemService(PowerManager.class);
        int thermal = Build.VERSION.SDK_INT >= 29 ? power.getCurrentThermalStatus() : -1;
        String[] levels = {"Normal", "Light", "Moderate", "Severe", "Critical", "Emergency", "Shutdown"};
        LinearLayout hero = card(body);
        hero.setBackground(new CircuitPanel());
        hero.setPadding(dp(18), dp(18), dp(12), dp(18));
        LinearLayout heroRow = row();
        LinearLayout heroCopy = column();
        push(heroCopy, overline("DEVICE STATUS"));
        gap(heroCopy, 10);
        TextView heroTitle = text("Power", 31, text, true);
        heroTitle.setTypeface(Typeface.create("sans-serif-light", Typeface.NORMAL));
        heroTitle.setLetterSpacing(-.055f);
        push(heroCopy, heroTitle);
        String thermalLabel = thermal >= 0 && thermal < levels.length ? levels[thermal] : "Unavailable";
        gap(heroCopy, 7);
        push(heroCopy, text("Thermals: " + thermalLabel, 13, muted, false));
        TextView batterySettings = button("Power controls", false, () -> openTool(2));
        batterySettings.setTextSize(12);
        gap(heroCopy, 11);
        push(heroCopy, batterySettings);
        weight(heroRow, heroCopy);
        space(heroRow);
        int orbitSize = getResources().getConfiguration().screenWidthDp < 350 ? 119 : 148;
        ChargingArtwork artwork = new ChargingArtwork(this, accent, text, muted, motion());
        heroRow.addView(artwork, new LinearLayout.LayoutParams(dp(orbitSize), dp(orbitSize)));
        push(hero, heroRow);
        gap(hero, 11);
        buttons(hero, "Root kernel", () -> openTool(ROOT), "Graphics", () -> openTool(1));

        LinearLayout health = card(body);
        health.setBackground(sheet(panel, 8, 24, 0));
        cardText(health, "Resource monitor", "Current system readings");
        gap(health, 14);
        metric(health, "Memory", AndroidTools.bytes(ram.availMem) + " free",
                AndroidTools.bytes(ram.totalMem) + " total",
                ram.totalMem == 0 ? 0 : (double) (ram.totalMem - ram.availMem) / ram.totalMem);
        gap(health, 12);
        metric(health, "Storage", AndroidTools.bytes(free) + " free", AndroidTools.bytes(total) + " total",
                total == 0 ? 0 : (double) (total - free) / total);
        if (thermal >= 0 && thermal < levels.length) {
            gap(health, 11);
            push(health, text("Thermal status \u00b7 " + levels[thermal], 12, muted, false));
        }

        accessCard(card(body), true);
        LinearLayout quick = column();
        push(body, quick);
        cardText(quick, "Quick actions", "Jump straight to the tools you use.");
        gap(quick, 13);
        quickPair(quick, "Graphics", "Frame & game", "game", () -> openTool(1),
                "Display", "Resolution & refresh", "display", () -> openTool(4));
        gap(quick, 8);
        quickPair(quick, "Android", "System options", "apps", () -> openTool(ANDROID),
                "Developer", "Advanced tools", "code", () -> openTool(DEVELOPER));
        gap(quick, 8);
        quickPair(quick, "Battery", "Power controls", "battery", () -> openTool(2),
                "Files", "Review storage", "storage", () -> go(2));
    }

    private void quickPair(LinearLayout parent, String lTitle, String lSub, String lIcon, Runnable left,
                           String rTitle, String rSub, String rIcon, Runnable right) {
        LinearLayout pair = row();
        weight(pair, quickTile(lTitle, lSub, lIcon, left));
        space(pair);
        weight(pair, quickTile(rTitle, rSub, rIcon, right));
        push(parent, pair);
    }
    private View quickTile(String title, String subtitle, String icon, Runnable action) {
        LinearLayout tile = column();
        tile.setPadding(dp(13), dp(12), dp(12), dp(12));
        tile.setMinimumHeight(dp(104));
        tile.setBackground(touch(panel, 15, 0));
        LinearLayout top = row();
        Icon emblem = new Icon(icon, accent);
        emblem.setBackground(fill(accentSoft, 10, 0));
        top.addView(emblem, new LinearLayout.LayoutParams(dp(35), dp(35)));
        weight(top, new View(this));
        top.addView(new Icon("right", muted), new LinearLayout.LayoutParams(dp(19), dp(19)));
        push(tile, top);
        gap(tile, 10);
        push(tile, text(title, 14, text, true));
        gap(tile, 3);
        push(tile, text(subtitle, 11, muted, false));
        tile.setContentDescription(title + ". " + subtitle);
        tile.setFocusable(true);
        tile.setOnClickListener(v -> { if (!busy) action.run(); });
        pressMotion(tile, .97f);
        return tile;
    }

    private void metric(LinearLayout card, String name, String value, String info, double ratio) {
        LinearLayout label = row();
        weight(label, text(name, 14, text, true));
        label.addView(text(value, 13, text, true));
        Icon metricIcon = new Icon(sectionIcon(name), accent);
        label.addView(metricIcon, 0, new LinearLayout.LayoutParams(dp(23), dp(23)));
        View metricGap = new View(this);
        label.addView(metricGap, 1, new LinearLayout.LayoutParams(dp(7), 1));
        push(card, label);
        gap(card, 7);
        progress(card, ratio);
        if (!info.isEmpty()) {
            gap(card, 4);
            push(card, text(info, 11, muted, false));
        }
    }
    private void progress(LinearLayout parent, double ratio) {
        double val = Math.max(0, Math.min(1, ratio));
        ResourceTrack track = new ResourceTrack((float) val);
        parent.addView(track, new LinearLayout.LayoutParams(-1, dp(9)));
        if (animateNext && motion()) {
            android.animation.ValueAnimator reveal = android.animation.ValueAnimator.ofFloat(0f, (float)val);
            track.value = 0;
            reveal.setDuration(520);
            reveal.setStartDelay(90);
            reveal.setInterpolator(new android.view.animation.DecelerateInterpolator(2));
            reveal.addUpdateListener(a -> {
                track.value = (Float)a.getAnimatedValue();
                track.invalidate();
            });
            track.addOnAttachStateChangeListener(new View.OnAttachStateChangeListener() {
                public void onViewAttachedToWindow(View v) {}
                public void onViewDetachedFromWindow(View v) { reveal.cancel(); }
            });
            reveal.start();
        }
    }

    private final class ResourceTrack extends View {
        float value;
        private final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        ResourceTrack(float value) {
            super(MainActivity.this);
            this.value = value;
            setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
        }
        @Override protected void onDraw(Canvas canvas) {
            super.onDraw(canvas);
            // Discrete technical meter; number and bar use the same actual resource reading.
            int segments = 32;
            float gap = dp(2), w = (getWidth() - gap * (segments - 1)) / segments;
            if (w <= 0) { segments = 10; w = (getWidth() - gap * (segments - 1)) / segments; }
            for (int i = 0; i < segments; i++) {
                float x = i * (w + gap);
                p.setColor(raised);
                canvas.drawRoundRect(x, 0, x + w, getHeight(), dp(1), dp(1), p);
                float part = Math.max(0f, Math.min(1f, value * segments - i));
                if (part > 0) {
                    p.setColor(accent);
                    canvas.drawRoundRect(x, 0, x + w * part, getHeight(), dp(1), dp(1), p);
                }
            }
        }
    }

    private void refreshApps() { refreshApps(true); }

    void refreshApps(boolean announceCount) {
        String prior = message;
        boolean showUnused = filter == UNUSED;
        task("Reading installed apps\u2026", () -> {
            List<OptimizerState.App> list = state.apps();
            Set<String> unused = null;
            if (showUnused) try { unused = state.unusedApps(); } catch (SecurityException ignored) { }
            return new AppInventory(list, unused);
        }, inventory -> {
            if (announceCount && appIcons != null) appIcons.clear();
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
            linkShizuku(body);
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
        if (apps == null) { push(appRows, text("Loading installed apps\u2026", 14, muted, false)); return; }
        if (filter == UNUSED) {
            String caption = !state.hasUsage() ? "Grant usage access to review apps you haven\u2019t opened recently."
                    : unusedApps == null ? "Android hasn\u2019t supplied usage history yet."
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
        TextView count = text(size + " matching apps" + (appSelected.isEmpty() ? "" : "  \u00b7  " + appSelected.size() + " selected"),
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
        bindAppIcon(icon, app.pkg(), 37);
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
                count.setText(size + " matching apps" + (appSelected.isEmpty() ? "" : "  \u00b7  " + appSelected.size() + " selected"));
            });
            r.addView(check);
        }
        push(border, r);
        border.setBackground(touch(panel, CORNER, line));
        border.setOnClickListener(v -> { if (!busy) appDetails(app); });
        border.setFocusable(true);
    }
    void bindAppIcon(ImageView icon, String pkg, int size) {
        if (appIcons != null) appIcons.bind(icon, pkg, dp(size));
        else icon.setImageDrawable(getPackageManager().getDefaultActivityIcon());
    }
    void appIdentity(LinearLayout parent, String pkg, String name, String detail) {
        LinearLayout identity = row();
        ImageView image = new ImageView(this);
        bindAppIcon(image, pkg, 42);
        identity.addView(image, new LinearLayout.LayoutParams(dp(42), dp(42)));
        space(identity);
        LinearLayout words = column();
        if (name != null && !name.isEmpty()) {
            push(words, text(name, 15, text, true));
            gap(words, 3);
        }
        if (detail != null && !detail.isEmpty()) push(words, text(detail, 12, muted, false));
        weight(identity, words);
        push(parent, identity);
    }
    View appChoice(OptimizerState.App app, Runnable action) {
        LinearLayout item = column();
        item.setPadding(dp(13), dp(10), dp(13), dp(10));
        appIdentity(item, app.pkg(), app.name, app.pkg());
        item.setBackground(touch(raised, 12, line));
        item.setFocusable(true);
        item.setContentDescription(app.name + ", " + app.pkg());
        item.setOnClickListener(v -> { if (!busy) action.run(); });
        return item;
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
        task("Reading " + app.name + "\u2026", () -> {
            String enabled = state.read("app:" + app.pkg());
            StorageStats stats = null;
            if (state.hasUsage()) try { stats = state.appStorage(app); } catch (Exception ignored) { }
            return new Info(enabled, stats);
        }, info -> {
            List<String> labels = new ArrayList<>();
            List<Runnable> actions = new ArrayList<>();
            add(labels, actions, "Android app info", () -> open(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                    AndroidTools.packageUri(app.pkg())), Settings.ACTION_APPLICATION_SETTINGS));
            add(labels, actions, "App notifications", () -> open(new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS)
                    .putExtra(Settings.EXTRA_APP_PACKAGE, app.pkg()), Settings.ACTION_APPLICATION_SETTINGS));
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
                    "  \u00b7  Data " + AndroidTools.bytes(Math.max(0, info.stats.getDataBytes() - info.stats.getCacheBytes())) +
                    "  \u00b7  Cache " + AndroidTools.bytes(info.stats.getCacheBytes());
            else if (!state.hasUsage()) summary += "\nUsage access lets Vyperia show app and cache sizes.";
            if (!app.allowed) summary += "\nProtected from freezing by Vyperia.";
            chooseApp(app, app.name, summary, labels, actions);
        });
    }
    private void clearCache(OptimizerState.App app, StorageStats stats, boolean useRoot) {
        String detail = stats == null ? "" : " Android reports " + AndroidTools.bytes(stats.getCacheBytes()) + " in cache.";
        confirm("Clear " + app.name + " cache?", "Android will remove temporary app files. The app may download them again." + detail,
                "Clear cache", () -> {
            IOptimizerShell current = shell;
            task("Clearing cache\u2026", () -> {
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
            task(action + " in progress\u2026", () -> {
                state.apply(current, "app:" + app.pkg(), app.name, old, newValue);
                return state.apps();
            }, list -> { apps = list; appSelected.clear(); render(false); announce(action + " complete"); });
        });
    }
    private void freezeSelection() {
        if (!connected()) { announce("Connect Shizuku to manage app states."); return; }
        if (appSelected.isEmpty()) { announce("Select apps using the checkboxes."); return; }
        List<OptimizerState.App> list = new ArrayList<>(appSelected);
        task("Checking selected app states\u2026", () -> {
            List<String> previous = new ArrayList<>();
            for (OptimizerState.App app : list) previous.add(state.read("app:" + app.pkg()));
            return previous;
        }, previous -> {
            AppPicker.confirm(this, "Freeze " + list.size() + " apps?", "Selected apps will stop running. Their original states are saved in Recovery.", "Freeze apps", list, () -> {
                IOptimizerShell current = shell;
                task("Freezing selected apps\u2026", () -> {
                    List<String> failures = new ArrayList<>();
                    for (int i = 0; i < list.size(); i++) {
                        OptimizerState.App app = list.get(i);
                        try { state.apply(current, "app:" + app.pkg(), app.name, previous.get(i), "3"); }
                        catch (Exception e) { failures.add(app.name + " \u2014 " + readable(e)); }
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
        String mode = duplicatesOnly ? " \u00b7 Exact duplicates" : largeOnly ? " \u00b7 10 MB and larger" : "";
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
                : "Android\u2019s storage settings show app usage. Cache-only cleanup in Vyperia needs a supported Android build and Shizuku.");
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
            push(results, text((fileOffset + 1) + "\u2013" + end + " of " + total + " files", 12, muted, false));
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
        return selected.size() + " selected  \u00b7  " + AndroidTools.bytes(bytes);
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
        task("Scanning " + cleanDir + "\u2026", () -> duplicates ? Cleaner.duplicates(scan) : Cleaner.inspect(scan, minimum), result -> {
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
        for (int i = 0; i < Math.min(picks.size(), 12); i++) preview.append("\n\u2022 ").append(picks.get(i).rel);
        if (picks.size() > 12) preview.append("\n\u2026 and ").append(picks.size() - 12).append(" more");
        confirm("Delete selected files?", preview.toString(), "Delete", () ->
                task("Deleting reviewed files\u2026", () -> Cleaner.delete(reviewed, picks), result -> {
                    resetClean();
                    render(false);
                    announce(result.count + " deleted  \u00b7  " + AndroidTools.bytes(result.bytes) + " freed  \u00b7  " + result.skipped + " skipped");
                }));
    }

    private void showTweaks() {
        heading("Tweaks", "Choose a control domain. Available features depend on your device and access.");
        LinearLayout selector = row();
        LinearLayout selectedTool = column();
        push(selectedTool, text(TOOLS[toolTab], 20, text, true));
        push(selectedTool, text(TOOL_DESCRIPTIONS[toolTab], 12, muted, false));
        weight(selector, selectedTool);
        space(selector);
        selector.addView(button(showToolPicker ? "Hide domains" : "Choose domain", false, () -> {
            showToolPicker = !showToolPicker;
            render(false);
        }));
        push(body, selector);
        gap(body, 10);
        if (showToolPicker) {
            // Equal-width tiles with wrapping labels; dismiss after selection to keep controls nearby.
            for (int i = 0; i < TOOLS.length; i += 2) {
                LinearLayout tabs = row();
                tabs.setGravity(Gravity.TOP);
                weight(tabs, toolTile(i));
                space(tabs);
                weight(tabs, toolTile(i + 1));
                push(body, tabs);
                gap(body, 7);
            }
        }
        gap(body, 8);
        push(body, overline(TOOLS[toolTab].toUpperCase(Locale.ROOT) + " / CONTROLS"));
        gap(body, 10);
        switch (toolTab) {
            case 1: tools.graphics(); break;
            case 2: tools.power(); break;
            case 3: tools.network(); break;
            case 4: tools.display(); break;
            case ROOT: rootTools.show(); break;
            case DEVELOPER: systemTools.developer(); break;
            case ANDROID: systemTools.android(); break;
            default: showGeneral();
        }
    }

    private View toolTile(int choice) {
        boolean current = toolTab == choice;
        int ink = current ? Appearance.legible(accent, accentSoft) : text;
        LinearLayout tile = row();
        tile.setPadding(dp(10), dp(11), dp(10), dp(11));
        tile.setMinimumHeight(dp(68));
        tile.setBackground(touch(current ? accentSoft : panel, 12, current ? accent : 0));
        pressMotion(tile, .965f);
        Icon icon = new Icon(TOOL_ICONS[choice], current ? ink : muted);
        tile.addView(icon, new LinearLayout.LayoutParams(dp(24), dp(24)));
        space(tile);
        LinearLayout copy = column();
        push(copy, text(TOOLS[choice], 13, ink, true));
        gap(copy, 2);
        push(copy, text(TOOL_DESCRIPTIONS[choice], 10, current ? ink : muted, false));
        weight(tile, copy);
        tile.setSelected(current);
        tile.setContentDescription(TOOLS[choice] + ". " + TOOL_DESCRIPTIONS[choice]);
        tile.setFocusable(true);
        tile.setOnClickListener(v -> openTool(choice));
        return tile;
    }

    private void showGeneral() {
        if (!connected()) {
            LinearLayout card = card(body);
            cardText(card, "Shizuku", "Connect to adjust animations and apply performance profiles.");
            linkShizuku(card);
        }
        systemTools.profiles();
        PerformanceLab.show(this);
        LinearLayout motion = card(body);
        cardText(motion, "Animation speed", "Shorter animations can make navigation feel quicker.");
        String[] animationStates = new String[3];
        for (int i = 0; i < 3; i++) animationStates[i] = state.read(AndroidTools.ANIMATIONS[i]);
        for (int i = 0; i < AndroidTools.ANIMATIONS.length; i++) {
            int index = i;
            String key = AndroidTools.ANIMATIONS[i], label = AndroidTools.ANIMATION_NAMES[i];
            gap(motion, 9);
            push(motion, button(label + "  \u00b7  " + scale(animationStates[i]), false, () ->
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
            if (!needAccess("screen_off_timeout")) return;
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
    private static String scale(String value) { return "null".equals(value) ? "Android default" : value + "\u00d7"; }
    private static String timeoutLabel(String value) {
        try {
            long seconds = Long.parseLong(value) / 1000;
            return seconds % 60 == 0 ? seconds / 60 + " min" : seconds + " sec";
        } catch (NumberFormatException e) { return "Android default"; }
    }
    private void offerScales(String label, String current, java.util.function.Consumer<String> change) {
        if (!needShell()) return;
        singles(label, new String[]{"Off", "0.25\u00d7", "0.5\u00d7", "1\u00d7", "1.5\u00d7", "2\u00d7", "Custom multiplier"}, pick -> {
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
        if (!needAccess(key)) return;
        String result = key.equals("battery_saver") ? (value.equals("1") ? "On" : "Off")
                : key.equals("screen_off_timeout") ? timeoutLabel(value)
                : Arrays.asList(AndroidTools.ANIMATIONS).contains(key) ? scale(value) : DeviceOptions.description(key, value);
        confirm("Change " + label.toLowerCase(Locale.ROOT) + "?", label + " \u00b7 " + result + "\nThe original value is saved in Recovery.",
                "Apply", () -> {
            IOptimizerShell current = shell;
            task("Applying " + label + "\u2026", () -> state.apply(current, key, label, expected, value),
                    done -> { render(false); announce(done.isEmpty() ? "Already set" : "Saved \u00b7 " + label); });
        });
    }
    private void animationPreset(String[] expected, String value) {
        confirm("Set all animation speeds?", "Apply " + scale(value) + " to window, transition, and animator scales.\n"
                + "The original values are saved in Recovery.", "Apply", () -> {
            IOptimizerShell current = shell;
            task("Applying animation speeds\u2026", () -> {
                List<String> failures = new ArrayList<>();
                for (int i = 0; i < 3; i++) {
                    try { state.apply(current, AndroidTools.ANIMATIONS[i], AndroidTools.ANIMATION_NAMES[i], expected[i], value); }
                    catch (Exception e) { failures.add(AndroidTools.ANIMATION_NAMES[i] + " \u2014 " + readable(e)); }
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

    boolean needAccess(String key) {
        if (connected()) return true;
        if (!DeviceOptions.canWriteLocally(key)) return needShell();
        if (Settings.System.canWrite(this)) return true;
        confirm("Allow system settings changes?", "Android lets Vyperia change settings such as screen timeout and rotation. Enable access, then return to choose a value.",
                "Open permission screen", this::writePermission);
        return false;
    }

    void writePermission() {
        open(new Intent(Settings.ACTION_MANAGE_WRITE_SETTINGS, AndroidTools.packageUri(getPackageName())), Settings.ACTION_SETTINGS);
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
        if (rows.isEmpty()) { cardText(card(body), "No backups yet", "Backups will appear here after you apply a tweak or change an app\u2019s state."); return; }
        if (!connected() && rows.stream().anyMatch(row -> !DeviceOptions.canWriteLocally(row.key))) {
            LinearLayout access = card(body);
            cardText(access, "Shizuku", "Some backups need Shizuku to restore.");
            linkShizuku(access);
        }
        for (OptimizerState.Backup backup : rows) {
            LinearLayout box = card(body);
            String detail = "Original: " + describe(backup.key, backup.original)
                    + "  \u00b7  Last change: " + describe(backup.key, backup.pending == null ? backup.last : backup.pending);
            int separator = backup.key.indexOf(':');
            String pkg = separator < 0 ? "" : backup.key.substring(separator + 1);
            if (PackageRules.valid(pkg)) appIdentity(box, pkg, backup.label, detail);
            else cardText(box, backup.label, detail);
            gap(box, 9);
            buttons(box, "Restore", () -> {
                if (!needAccess(backup.key)) return;
                confirm("Restore " + backup.label + "?", "Restore the original value: " + describe(backup.key, backup.original),
                        "Restore", () -> {
                    IOptimizerShell current = shell;
                    task("Restoring\u2026", () -> { state.restore(current, backup); return backup.label; }, label -> {
                        apps = null; appSelected.clear(); render(false); announce("Restored \u00b7 " + label);
                    });
                });
            }, "Forget backup", () -> confirm("Forget this backup?", "This keeps the current Android setting and removes the saved original value.",
                    "Forget", () -> task("Removing backup\u2026", () -> { state.forget(backup.key); return backup.label; },
                            label -> { render(false); announce("Removed backup \u00b7 " + label); })));
        }
    }
    static String describe(String key, String value) {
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
        heading("Settings", null);
        showAppearance();
        accessCard(card(body), false);

        LinearLayout links = card(body);
        cardText(links, "App permissions", null);
        gap(links, 9);
        buttons(links, storageAllowed() ? "Storage settings" : "Storage access",
                storageAllowed() ? () -> settings(Settings.ACTION_INTERNAL_STORAGE_SETTINGS) : this::storagePermission,
                "Usage access", () -> settings(Settings.ACTION_USAGE_ACCESS_SETTINGS));
        gap(links, 8);
        push(links, button(Settings.System.canWrite(this) ? "System settings access" : "Allow system settings changes",
                false, this::writePermission));
        LinearLayout updates = card(body);
        cardText(updates, "Updates", "Installed v" + version());
        gap(updates, 9);
        buttons(updates, "Check for update", () -> task("Checking GitHub\u2026", AndroidTools::releaseTag, latest -> {
            if (latest == null) announce("GitHub has no published Android APK.");
            else if (AndroidTools.newer(latest.version, version())) confirm("Update v" + latest.version + " available",
                    "Open GitHub to download the latest APK.", "Download APK", () -> url(latest.download));
            else announce("You have the latest Android release (v" + latest.version + ").");
        }), "Release notes", () -> url(AndroidTools.RELEASE));
        gap(updates, 8);
        push(updates, button("Source code on GitHub", false, () -> url(AndroidTools.PROJECT)));
        gap(updates, 8);
        push(updates, button("Open source notices", false, () -> task("Reading notices\u2026", () -> {
            try (java.io.InputStream input = getAssets().open("Shizuku-LICENSE.txt");
                 java.io.ByteArrayOutputStream out = new java.io.ByteArrayOutputStream()) {
                byte[] bytes = new byte[2048];
                int count;
                while ((count = input.read(bytes)) != -1) out.write(bytes, 0, count);
                return new String(out.toByteArray(), java.nio.charset.StandardCharsets.UTF_8);
            }
        }, notice -> tell("Shizuku API", notice))));
    }

    private void showAppearance() {
        LinearLayout card = card(body);
        cardText(card, "Appearance", "Theme \u00b7 " + appearance.theme.name);
        gap(card, 11);
        boolean animated = prefs.getBoolean("interface_motion", true);
        control(card, "Interface transitions", "Smooth page movement; follows the system animation setting.",
                animated ? "On" : "Off", () -> {
                    prefs.edit().putBoolean("interface_motion", !animated).apply();
                    animateNext = !animated;
                    render(false);
                });
        gap(card, 11);
        for (int i = 0; i <= Appearance.PRESETS.length; i += 2) {
            LinearLayout pair = row();
            for (int j = i; j < i + 2; j++) {
                if (j != i) space(pair);
                if (j < Appearance.PRESETS.length) {
                    Appearance.Theme theme = Appearance.PRESETS[j];
                    weight(pair, themeChip(theme, () -> selectTheme(theme)));
                } else if (j == Appearance.PRESETS.length) weight(pair, themeChip(new Appearance.Theme(Appearance.CUSTOM,
                        prefs.getInt("theme_bg", bg), prefs.getInt("theme_accent", appearance.theme.accent)),
                        this::customColors));
                else weight(pair, new View(this));
            }
            push(card, pair);
            if (i + 2 <= Appearance.PRESETS.length) gap(card, 8);
        }
    }

    private TextView themeChip(Appearance.Theme theme, Runnable choose) {
        boolean selected = theme.name.equals(appearance.theme.name);
        TextView chip = button(theme.name, false, choose);
        chip.setTextColor(Appearance.legible(theme.accent, theme.bg));
        chip.setBackground(touch(theme.bg, CORNER, selected ? accent : line));
        chip.setSelected(selected);
        return chip;
    }

    private void selectTheme(Appearance.Theme theme) {
        Appearance.save(prefs, theme);
        if (new Appearance(theme).light != light) recreate();
        else {
            palette();
            render(false);
        }
    }

    private void customColors() {
        LinearLayout fields = column();
        fields.setPadding(dp(20), dp(6), dp(20), dp(4));
        EditText base = searchField("#000000", "Background hex color",
                Appearance.hex(prefs.getInt("theme_bg", bg)));
        EditText ink = searchField("#5865F2", "Accent hex color",
                Appearance.hex(prefs.getInt("theme_accent", appearance.theme.accent)));
        int hexInput = android.text.InputType.TYPE_CLASS_TEXT | android.text.InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS;
        base.setInputType(hexInput);
        ink.setInputType(hexInput);
        base.setSelectAllOnFocus(true);
        ink.setSelectAllOnFocus(true);
        push(fields, text("Background", 14, text, true));
        gap(fields, 6);
        push(fields, base);
        gap(fields, 10);
        push(fields, text("Accent", 14, text, true));
        gap(fields, 6);
        push(fields, ink);
        gap(fields, 12);
        TextView sample = button("Preview", true, () -> { });
        sample.setClickable(false);
        sample.setFocusable(false);
        push(fields, sample);
        Runnable preview = () -> {
            try {
                int background = Appearance.parse(base.getText().toString());
                int accentColor = Appearance.parse(ink.getText().toString());
                Appearance theme = new Appearance(new Appearance.Theme(Appearance.CUSTOM, background, accentColor));
                sample.setTextColor(theme.accentInk);
                android.graphics.drawable.LayerDrawable previewShape = new android.graphics.drawable.LayerDrawable(
                        new Drawable[]{fill(background, CORNER, line), fill(accentColor, CORNER, theme.line)});
                previewShape.setLayerInset(1, dp(8), dp(6), dp(8), dp(6));
                sample.setBackground(previewShape);
            } catch (IllegalArgumentException ignored) { }
        };
        TextWatcher colors = new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence value, int start, int count, int after) { }
            @Override public void onTextChanged(CharSequence value, int start, int before, int count) { preview.run(); }
            @Override public void afterTextChanged(Editable value) { }
        };
        base.addTextChangedListener(colors);
        ink.addTextChangedListener(colors);
        preview.run();
        AlertDialog dialog = new AlertDialog.Builder(this).setTitle("Custom colors").setView(fields)
                .setNegativeButton("Cancel", null).setPositiveButton("Apply", null).show();
        styleDialog(dialog);
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(view -> {
            int background, accentColor;
            try { background = Appearance.parse(base.getText().toString()); }
            catch (IllegalArgumentException e) { base.setError(e.getMessage()); return; }
            try { accentColor = Appearance.parse(ink.getText().toString()); }
            catch (IllegalArgumentException e) { ink.setError(e.getMessage()); return; }
            dialog.dismiss();
            selectTheme(new Appearance.Theme(Appearance.CUSTOM, background, accentColor));
        });
    }

    void settings(String action) { open(new Intent(action), Settings.ACTION_SETTINGS); }
    void url(String link) { open(new Intent(Intent.ACTION_VIEW, Uri.parse(link)), null); }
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
        return msg.length() > 700 ? msg.substring(0, 700) + "\u2026" : msg;
    }
    private void error(Exception e) { tell("Could not complete the action", readable(e)); }
    AlertDialog.Builder dialogBuilder() {
        return new AlertDialog.Builder(this) {
            @Override public AlertDialog show() { return styleDialog(super.show()); }
        };
    }
    AlertDialog styleDialog(AlertDialog dialog) {
        if (dialog.getWindow() != null) {
            android.graphics.drawable.InsetDrawable inset = new android.graphics.drawable.InsetDrawable(
                    sheet(panel, 23, 15, line), dp(14));
            dialog.getWindow().setBackgroundDrawable(inset);
            int maxWidth = dp(530);
            int available = getResources().getDisplayMetrics().widthPixels - dp(18);
            dialog.getWindow().setLayout(Math.min(maxWidth, available), -2);
        }
        for (int id : new int[]{AlertDialog.BUTTON_POSITIVE, AlertDialog.BUTTON_NEGATIVE, AlertDialog.BUTTON_NEUTRAL}) {
            android.widget.Button b = dialog.getButton(id);
            if (b == null) continue;
            b.setAllCaps(false);
            b.setTextColor(id == AlertDialog.BUTTON_POSITIVE ? accent : muted);
        }
        if (motion() && dialog.getWindow() != null) {
            View content = dialog.getWindow().getDecorView();
            content.setAlpha(.75f);
            content.setTranslationY(dp(8));
            content.animate().alpha(1f).translationY(0f).setDuration(200).start();
        }
        return dialog;
    }
    void tell(String title, String message) {
        if (!destroyed) styleDialog(new AlertDialog.Builder(this).setTitle(title).setMessage(message)
                .setPositiveButton("Close", null).show());
    }
    void confirm(String title, String msg, String yes, Runnable run) {
        if (!destroyed) styleDialog(new AlertDialog.Builder(this).setTitle(title).setMessage(msg)
                .setNegativeButton("Cancel", null).setPositiveButton(yes, (dialog, id) -> run.run()).show());
    }
    void singles(String title, String[] items, java.util.function.Consumer<String> act) {
        styleDialog(new AlertDialog.Builder(this).setTitle(title).setItems(items, (dialog, row) -> act.accept(items[row]))
                .setNegativeButton("Cancel", null).show());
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
        styleDialog(dialog);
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
        chooseApp(null, title, info, labels, runs);
    }
    void chooseApp(OptimizerState.App app, String title, String info, List<String> labels, List<Runnable> runs) {
        LinearLayout card = column();
        card.setPadding(dp(22), dp(12), dp(22), dp(7));
        if (app == null) push(card, text(info, 13, muted, false));
        else appIdentity(card, app.pkg(), null, info);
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
        styleDialog(dialog);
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

    /** Hand-drawn circuit layout for the featured power panel. Pure static decoration. */
    private final class CircuitPanel extends Drawable {
        private final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final android.graphics.Path shape = new android.graphics.Path();
        private final android.graphics.Path trace = new android.graphics.Path();
        @Override public void draw(Canvas c) {
            android.graphics.Rect r = getBounds();
            float l=r.left, t=r.top, w=r.width(), h=r.height();
            if (w <= 0 || h <= 0) return;
            shape.reset();
            RectF box = new RectF(l,t,l+w,t+h);
            shape.addRoundRect(box, new float[]{dp(28),dp(28),dp(7),dp(7),dp(28),dp(28),dp(7),dp(7)},
                    android.graphics.Path.Direction.CW);
            p.setStyle(Paint.Style.FILL);
            p.setShader(new android.graphics.LinearGradient(l,t,l+w,t+h,
                    new int[]{Appearance.mix(panel, accent, light ? .07f : .12f),panel,bg}, null,
                    android.graphics.Shader.TileMode.CLAMP));
            c.drawPath(shape,p);
            p.setShader(null);
            c.save(); c.clipPath(shape);
            p.setStyle(Paint.Style.STROKE);
            p.setStrokeWidth(dp(1));
            p.setColor(Appearance.mix(panel, accent, light ? .14f : .20f));
            // Traces enter only from the perimeter so they do not obscure copy or controls.
            for (int i=0; i<4; i++) {
                float inset=dp(9+i*8), start=l+w-dp(72+i*12);
                trace.reset(); trace.moveTo(start,t+dp(4)); trace.lineTo(start+dp(15), t+inset);
                trace.lineTo(l+w-inset,t+inset); trace.lineTo(l+w-inset,t+dp(42+i*7));
                c.drawPath(trace,p);
                c.drawCircle(start,t+dp(4),dp(2),p);
            }
            for (int i=0; i<3; i++) {
                float y=t+h-dp(7+i*9);
                trace.reset(); trace.moveTo(l+dp(2),y); trace.lineTo(l+dp(26+i*7),y);
                trace.lineTo(l+dp(42+i*7),y-dp(12));
                c.drawPath(trace,p);
            }
            c.restore();
            p.setColor(line); p.setStrokeWidth(dp(1)); c.drawPath(shape,p);
        }
        @Override public void setAlpha(int alpha) {}
        @Override public void setColorFilter(android.graphics.ColorFilter filter) {}
        @Override public int getOpacity() { return android.graphics.PixelFormat.TRANSLUCENT; }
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
            float s = Math.min(getWidth(), getHeight()) /
                    (name.equals("settings") || name.equals("back") ? 41f : getWidth() > getHeight() ? 32f : 31f);
            canvas.save();
            canvas.translate(getWidth() / 2f - s * 12, getHeight() / 2f - s * 12);
            canvas.scale(s, s);
            switch (name) {
                case "back":
                    draw(canvas, 13,5, 6,12, 13,19);
                    draw(canvas, 6,12, 21,12);
                    break;
                case "right":
                    draw(canvas, 9,5, 16,12, 9,19);
                    break;
                case "home":
                    canvas.drawArc(new RectF(3,3,21,21), 145,250,false,paint);
                    draw(canvas, 6,16, 8,11, 11,16, 14,7, 18,16);
                    canvas.drawCircle(12,21,1,paint);
                    break;
                case "apps":
                    canvas.drawRoundRect(new RectF(3,3,10,10),2,2,paint);
                    canvas.drawRoundRect(new RectF(3,14,10,21),2,2,paint);
                    canvas.drawRoundRect(new RectF(14,14,21,21),2,2,paint);
                    draw(canvas,17.5f,3,21,6.5f,17.5f,10,14,6.5f,17.5f,3);
                    break;
                case "clean":
                    draw(canvas, 4,15,12,7,15,10,7,18,4,15);
                    draw(canvas, 13,6,15,4,20,9,18,11);
                    draw(canvas, 3,7,3,11); draw(canvas,1,9,5,9);
                    draw(canvas,17,15,17,21); draw(canvas,14,18,20,18);
                    break;
                case "tune":
                    for (int x : new int[]{5,12,19}) {
                        int y = x == 12 ? 15 : x == 5 ? 7 : 10;
                        draw(canvas, x,3, x,y-2);
                        draw(canvas, x,y+2, x,21);
                        canvas.drawCircle(x,y,2,paint);
                    }
                    break;
                case "game":
                    canvas.drawRoundRect(new RectF(3,7,21,17), 3, 3, paint);
                    draw(canvas, 6,12,10,12); draw(canvas,8,10,8,14);
                    canvas.drawCircle(15,11,1,paint); canvas.drawCircle(18,14,1,paint);
                    break;
                case "battery":
                    canvas.drawRoundRect(new RectF(5,5,19,21), 2,2,paint);
                    draw(canvas,9,3,15,3); draw(canvas,13,8,10,13,14,13,11,18);
                    break;
                case "wifi":
                    canvas.drawArc(new RectF(2,4,22,22),220,100,false,paint);
                    canvas.drawArc(new RectF(6,9,18,21),220,100,false,paint);
                    canvas.drawCircle(12,19,1,paint);
                    break;
                case "display":
                    canvas.drawRoundRect(new RectF(3,4,21,17), 2,2,paint);
                    draw(canvas,12,17,12,21); draw(canvas,7,21,17,21);
                    break;
                case "chip":
                    canvas.drawRoundRect(new RectF(6,6,18,18), 2,2,paint);
                    canvas.drawRect(9,9,15,15,paint);
                    for (int i : new int[]{9,15}) {
                        draw(canvas,i,3,i,6); draw(canvas,i,18,i,21);
                        draw(canvas,3,i,6,i); draw(canvas,18,i,21,i);
                    }
                    break;
                case "code":
                    draw(canvas,9,6,3,12,9,18); draw(canvas,15,6,21,12,15,18);
                    draw(canvas,14,4,10,20);
                    break;
                case "key":
                    canvas.drawCircle(8,8,4,paint);
                    draw(canvas,11,11,20,20,17,20,17,17,14,17,14,14);
                    break;
                case "memory":
                    canvas.drawRoundRect(new RectF(3,6,21,18), 1.7f,1.7f,paint);
                    for (int x : new int[]{7,12,17}) {
                        canvas.drawRect(x-1,9,x+1,14,paint);
                        draw(canvas,x,18,x,21);
                    }
                    break;
                case "storage":
                    canvas.drawRoundRect(new RectF(3,4,21,20), 3,3,paint);
                    draw(canvas,6,15,18,15);
                    canvas.drawCircle(16,17.5f,1,paint);
                    break;
                case "thermal":
                    canvas.drawRoundRect(new RectF(10,3,14,16),2,2,paint);
                    canvas.drawCircle(12,18,3.8f,paint);
                    draw(canvas,12,8,12,18); draw(canvas,16,6,19,6); draw(canvas,16,10,18,10);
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
