package com.vyperia.optimizer;

import android.app.admin.DevicePolicyManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ApplicationInfo;
import android.content.pm.PackageInfo;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.view.inputmethod.InputMethod;
import java.util.Arrays;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.regex.Pattern;

final class PackageRules {
    private static final Pattern PACKAGE = Pattern.compile("[A-Za-z][A-Za-z0-9_]*(\\.[A-Za-z][A-Za-z0-9_]*)+");
    private static final Set<String> BLOCKED = new HashSet<>(Arrays.asList(
            "com.android.systemui", "com.android.settings", "com.android.vending",
            "com.google.android.gms", "com.google.android.gsf", "com.android.phone",
            "com.android.providers.downloads", "com.android.providers.media",
            "com.android.permissioncontroller", "com.google.android.permissioncontroller",
            "com.android.shell", "com.android.bluetooth", "com.android.nfc",
            "moe.shizuku.privileged.api", "com.topjohnwu.magisk",
            "com.termux", "com.termux.api", "com.vyperia.androidmcp", "com.vyperia.optimizer"
    ));
    private static final Set<String> OPTIONAL = new HashSet<>(Arrays.asList(
            "com.android.chrome", "com.google.android.youtube", "com.google.android.apps.youtube.music",
            "com.google.android.apps.tachyon", "com.google.android.apps.meetings",
            "com.google.android.apps.photos", "com.google.android.apps.magazines",
            "com.google.android.apps.books", "com.google.android.videos", "com.google.android.music",
            "com.google.android.gm", "com.google.android.apps.maps", "com.google.android.apps.docs",
            "com.google.android.apps.fitness", "com.google.android.apps.wellbeing",
            "com.google.android.apps.walletnfcrel", "com.google.android.apps.podcasts",
            "com.android.dreams.basic", "com.android.dreams.phototable",
            "com.facebook.appmanager", "com.facebook.services", "com.facebook.system", "com.facebook.katana",
            "com.microsoft.skydrive", "com.microsoft.office.officehubrow", "com.microsoft.appmanager",
            "com.netflix.partner.activation", "com.netflix.mediaclient", "com.spotify.music",
            "com.samsung.android.arzone", "com.samsung.android.aremoji", "com.samsung.android.ardrawing",
            "com.samsung.android.app.spage", "com.samsung.android.app.notes",
            "com.samsung.android.game.gamehome", "com.samsung.android.voc", "com.samsung.android.app.tips",
            "com.samsung.android.app.reminder", "com.samsung.android.samsungpass",
            "com.miui.analytics", "com.miui.msa.global", "com.miui.videoplayer",
            "com.miui.player", "com.miui.weather2", "com.miui.bugreport",
            "com.xiaomi.mipicks", "com.xiaomi.midrop", "com.xiaomi.scanner",
            "com.coloros.weather2", "com.coloros.calculator", "com.heytap.music",
            "com.heytap.browser", "com.oppo.market", "com.realme.store"
    ));

    static boolean valid(String pkg) {
        return pkg != null && pkg.length() <= 255 && PACKAGE.matcher(pkg).matches();
    }
    static boolean system(ApplicationInfo app) {
        return (app.flags & (ApplicationInfo.FLAG_SYSTEM | ApplicationInfo.FLAG_UPDATED_SYSTEM_APP)) != 0;
    }
    static Set<String> protectedPackages(Context ctx) {
        Set<String> result = new HashSet<>(BLOCKED);
        result.add(ctx.getPackageName());
        PackageManager pm = ctx.getPackageManager();
        Intent home = new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME);
        Intent keyboard = new Intent(InputMethod.SERVICE_INTERFACE);
        for (ResolveInfo item : pm.queryIntentActivities(home, PackageManager.MATCH_DISABLED_COMPONENTS))
            result.add(item.activityInfo.packageName);
        for (ResolveInfo item : pm.queryIntentServices(keyboard, PackageManager.MATCH_DISABLED_COMPONENTS))
            result.add(item.serviceInfo.packageName);
        DevicePolicyManager policy = ctx.getSystemService(DevicePolicyManager.class);
        try {
            List<ComponentName> admins = policy.getActiveAdmins();
            if (admins != null) for (ComponentName component : admins) result.add(component.getPackageName());
        } catch (SecurityException ignored) { }
        return result;
    }
    static boolean manageable(Context ctx, ApplicationInfo app, Set<String> protect) {
        if (!valid(app.packageName) || protect.contains(app.packageName)
                || app.packageName.equals(ctx.getPackageName()) || app.uid % 100000 < 10000
                || system(app) && !OPTIONAL.contains(app.packageName)) return false;
        try {
            PackageInfo pkg = ctx.getPackageManager().getPackageInfo(app.packageName, PackageManager.MATCH_UNINSTALLED_PACKAGES);
            return pkg.sharedUserId == null;
        } catch (PackageManager.NameNotFoundException e) {
            return false;
        }
    }
}
