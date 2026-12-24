package com.vyperia.optimizer;

import android.content.Context;
import android.content.SharedPreferences;
import android.content.pm.FeatureInfo;
import android.content.pm.PackageManager;
import android.widget.LinearLayout;
import org.json.JSONObject;
import java.util.Locale;

final class GpuPerformanceLab {
    private static final String STORE="gpu_performance_lab_v1";
    static void show(MainActivity a) {
        SharedPreferences prefs=a.getSharedPreferences(STORE,Context.MODE_PRIVATE);
        JSONObject last=parse(prefs.getString("last","")), base=parse(prefs.getString("baseline",""));
        LinearLayout c=a.card(a.body);
        a.cardText(c,"GPU render lab","Test the actual OpenGL ES driver using a fixed offscreen shader. Compare the same work after tuning GPU clocks or drivers.");
        a.gap(c,8);
        a.push(c,a.text("Vulkan capability: "+vulkan(a.getPackageManager()),12,a.muted,false));
        if(last!=null){
            a.gap(c,9);
            a.push(c,a.text(last.optString("renderer"),15,a.text,true));
            a.push(c,a.text(last.optString("version"),12,a.muted,false));
            a.gap(c,8);
            double med=last.optDouble("median"),p95=last.optDouble("p95");
            a.push(c,a.text(String.format(Locale.US,"Median %.2f ms  /  P95 %.2f ms",med,p95),16,a.text,true));
            if(base!=null)
                a.push(c,a.text(String.format(Locale.US,"%+.1f%% median time vs baseline (lower is better)",(med/base.optDouble("median")-1)*100),13,a.muted,false));
            a.push(c,a.text(last.optInt("count")+" completed frames at 1280 x 720. Not game FPS or screen refresh.",12,a.muted,false));
        }else{
            a.push(c,a.text("No GPU sample yet. The first run becomes your baseline.",13,a.muted,false));
        }
        a.gap(c,8);
        a.push(c,a.button(last==null?"Measure GPU renderer":"Repeat GPU test",true,()->a.confirm("Run GPU test?",
                "This runs a short offscreen OpenGL ES shader. It does not change drivers or settings. Let the device cool and stop gaming first for a meaningful comparison.","Run",()->a.task("Measuring GPU...",()->measure(a),result->{
                    SharedPreferences.Editor e=prefs.edit().putString("last",result.toString());
                    if(base==null)e.putString("baseline",result.toString());
                    e.apply();a.announce("GPU test complete");a.render(false);
                }))));
        if(last!=null){
            a.gap(c,6);
            a.push(c,a.button("Use GPU result as baseline",false,()->a.confirm("Replace GPU baseline?","Future GPU samples will compare against this result.","Replace",()->{
                prefs.edit().putString("baseline",last.toString()).apply();a.render(false);
            })));
        }
        a.gap(c,8);
        a.push(c,a.text("Renderer shown is this optimizer's OpenGL ES context. Apps may use their own native Vulkan renderer. Use Graphics for per-app ANGLE/native driver preferences.",12,a.muted,false));
    }
    private static String vulkan(PackageManager pm){
        for(FeatureInfo f:pm.getSystemAvailableFeatures())if(PackageManager.FEATURE_VULKAN_HARDWARE_VERSION.equals(f.name)){
            int v=f.version;
            return ((v>>>22)&127)+"."+((v>>>12)&1023)+"."+(v&4095)+" (Android-reported)";
        }
        return "Not reported";
    }
    private static JSONObject parse(String s){
        try{
            JSONObject j=new JSONObject(s);
            if(!GpuProbe.WORKLOAD.equals(j.optString("workload")))return null;
            double x=j.optDouble("median"),p=j.optDouble("p95");
            if(!Double.isFinite(x)||x<=0||!Double.isFinite(p)||p<x||j.optInt("count")<8)return null;
            return j;
        }catch(Exception e){return null;}
    }
    private static JSONObject measure(Context ctx)throws Exception{
        GpuProbe.Result r=GpuProbe.run(PerformanceLab.guard(ctx));
        return new JSONObject().put("workload",GpuProbe.WORKLOAD).put("vendor",r.vendor).put("renderer",r.renderer)
                .put("version",r.version).put("median",r.medianMs).put("p95",r.p95Ms).put("count",r.samples)
                .put("time",System.currentTimeMillis());
    }
}
