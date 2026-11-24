package com.vyperia.optimizer;

import android.content.ComponentName;
import android.content.Context;
import android.content.ServiceConnection;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.os.Handler;
import android.os.IBinder;
import rikka.shizuku.Shizuku;

final class ShizukuAccess {
    static final String PKG = "moe.shizuku.privileged.api";
    static final String GUIDE = "https://shizuku.rikka.app/guide/setup/";
    private static final int PERMISSION = 301;
    private static final String AUTO = "shizuku_auto";
    private final Handler main;
    private final SharedPreferences prefs;
    private final Shizuku.UserServiceArgs args;
    private final Runnable changed, openManager;
    private final java.util.function.Consumer<String> feedback;
    private final Shizuku.OnBinderReceivedListener received = this::reconcile;
    private final Shizuku.OnBinderDeadListener dead = this::reconcile;
    private final Shizuku.OnRequestPermissionResultListener permission = this::permissionResult;
    private final Runnable timeout = this::timedOut;
    private final Runnable retry = this::reconcile;
    private Link link;
    private IOptimizerShell service;
    private Status status = Status.STOPPED;
    private boolean active, closed, paused, failed, permitting;
    private int retries;

    enum Status {
        STOPPED("Start Shizuku", "Start Shizuku"),
        NEEDS_PERMISSION("Permission needed", "Authorize Shizuku"),
        CONNECTING("Connecting automatically", "Connecting…"),
        CONNECTED("Connected", ""),
        PAUSED("Auto-connect paused", "Resume Shizuku"),
        FAILED("Connection failed", "Retry connection");

        final String label, action;

        Status(String label, String action) {
            this.label = label;
            this.action = action;
        }
    }

    ShizukuAccess(Context context, Handler main, SharedPreferences prefs, Runnable changed, Runnable openManager,
                  java.util.function.Consumer<String> feedback) {
        this.main = main;
        this.prefs = prefs;
        this.changed = changed;
        this.openManager = openManager;
        this.feedback = feedback;
        paused = !prefs.getBoolean(AUTO, true);
        args = new Shizuku.UserServiceArgs(new ComponentName(context, OptimizerShell.class))
                .processNameSuffix("optimizer_shell").tag("optimizer").daemon(false).version(6);
    }

    void start() {
        Shizuku.addBinderDeadListener(dead, main);
        Shizuku.addRequestPermissionResultListener(permission, main);
        Shizuku.addBinderReceivedListenerSticky(received, main);
    }

    void resume() {
        active = true;
        retries = 0;
        failed = false;
        reconcile();
    }

    void stop() {
        active = false;
        main.removeCallbacks(retry);
    }

    void close() {
        closed = true;
        stop();
        Shizuku.removeBinderReceivedListener(received);
        Shizuku.removeBinderDeadListener(dead);
        Shizuku.removeRequestPermissionResultListener(permission);
        clear();
    }

    Status status() { return status; }
    IOptimizerShell service() { return service; }
    boolean paused() { return paused; }

    void pause() {
        setPaused(true);
        clear();
        setStatus(Status.PAUSED);
    }

    void connect() {
        setPaused(false);
        retries = 0;
        failed = false;
        reconcile();
        if (!running()) {
            openManager.run();
            return;
        }
        if (permitting || granted()) return;
        try {
            if (Shizuku.shouldShowRequestPermissionRationale()) {
                feedback.accept("Allow Vyperia Optimizer in Shizuku’s authorized apps.");
                openManager.run();
            } else {
                permitting = true;
                Shizuku.requestPermission(PERMISSION);
            }
        } catch (RuntimeException e) {
            permitting = false;
            feedback.accept("Shizuku could not open the permission request.");
        }
    }

    private void setPaused(boolean value) {
        paused = value;
        prefs.edit().putBoolean(AUTO, !value).apply();
    }

    private void permissionResult(int request, int granted) {
        if (closed || request != PERMISSION) return;
        permitting = false;
        if (granted != PackageManager.PERMISSION_GRANTED) feedback.accept("Shizuku permission was declined.");
        reconcile();
    }

    private void reconcile() {
        if (closed) return;
        if (paused || !running() || !granted()) {
            boolean started = running();
            Status next = paused ? Status.PAUSED : started ? Status.NEEDS_PERMISSION : Status.STOPPED;
            if (!started) {
                failed = false;
                permitting = false;
                retries = 0;
            }
            clear();
            setStatus(next);
            return;
        }
        if (service != null && service.asBinder().isBinderAlive()) return;
        if (link != null && service == null) return;
        if (active && !failed) bind();
    }

    private void bind() {
        clear();
        Link attempt = new Link();
        link = attempt;
        setStatus(Status.CONNECTING);
        main.postDelayed(timeout, 12000);
        try { Shizuku.bindUserService(args, attempt); }
        catch (RuntimeException e) { failed(); }
    }

    private void timedOut() {
        if (link != null && service == null) failed();
    }

    private void failed() {
        clear();
        if (!running() || !granted()) {
            reconcile();
            return;
        }
        if (active && retries++ == 0) {
            setStatus(Status.CONNECTING);
            main.postDelayed(retry, 1500);
        } else {
            failed = true;
            setStatus(Status.FAILED);
        }
    }

    private void clear() {
        main.removeCallbacks(timeout);
        main.removeCallbacks(retry);
        Link old = link;
        link = null;
        service = null;
        if (old == null) return;
        try { Shizuku.unbindUserService(args, old, false); }
        catch (RuntimeException ignored) { }
    }

    private void setStatus(Status value) {
        if (value == status) return;
        status = value;
        changed.run();
    }

    private static boolean running() {
        try { return Shizuku.pingBinder(); }
        catch (RuntimeException e) { return false; }
    }

    private static boolean granted() {
        try { return Shizuku.checkSelfPermission() == PackageManager.PERMISSION_GRANTED; }
        catch (RuntimeException e) { return false; }
    }

    private final class Link implements ServiceConnection {
        @Override public void onServiceConnected(ComponentName name, IBinder binder) {
            if (closed || link != this) return;
            if (binder == null || !binder.isBinderAlive()) { failed(); return; }
            main.removeCallbacks(timeout);
            service = IOptimizerShell.Stub.asInterface(binder);
            setStatus(Status.CONNECTED);
        }

        @Override public void onServiceDisconnected(ComponentName name) {
            if (!closed && link == this) failed();
        }
    }
}
