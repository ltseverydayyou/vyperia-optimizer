package com.vyperia.optimizer;

import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Rect;
import android.graphics.drawable.Drawable;
import android.os.Handler;
import android.os.Looper;
import android.util.LruCache;
import android.widget.ImageView;
import java.lang.ref.WeakReference;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** Loads real launcher icons off the UI thread; recycled views never receive another app's icon. */
final class AppIcons {
    private final PackageManager pm;
    private final ExecutorService executor=Executors.newFixedThreadPool(2);
    private final Handler main=new Handler(Looper.getMainLooper());
    private final LruCache<String,Bitmap> cache=new LruCache<String,Bitmap>(4*1024*1024) {
        @Override protected int sizeOf(String key,Bitmap icon){return icon.getAllocationByteCount();}
    };
    private volatile int generation;
    private volatile boolean closed;
    AppIcons(Context context){pm=context.getApplicationContext().getPackageManager();}
    void clear(){generation++;cache.evictAll();}
    void close(){closed=true;clear();executor.shutdownNow();main.removeCallbacksAndMessages(null);}
    void bind(ImageView view,String pkg,int px){
        Object request=new Object();
        view.setTag(request);
        view.setScaleType(ImageView.ScaleType.FIT_CENTER);
        view.setImportantForAccessibility(android.view.View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        if(closed)return;
        final int size=Math.min(192,Math.max(24,px));
        final int batch=generation;
        String key=pkg+":"+size;
        Bitmap cached=cache.get(key);
        if(cached!=null){view.setImageBitmap(cached);return;}
        view.setImageDrawable(pm.getDefaultActivityIcon());
        WeakReference<ImageView> target=new WeakReference<>(view);
        executor.execute(()->{
            Bitmap bitmap=cache.get(key);
            if(bitmap==null && !closed && batch==generation){
                try {bitmap=render(load(pkg),size);}catch(Exception ignored){}
                if(bitmap!=null && !closed && batch==generation)cache.put(key,bitmap);
            }
            if(bitmap==null||closed||batch!=generation)return;
            Bitmap loaded=bitmap;
            main.post(()->{
                ImageView current=target.get();
                if(!closed && batch==generation && current!=null && current.getTag()==request)current.setImageBitmap(loaded);
            });
        });
    }
    private Drawable load(String pkg)throws PackageManager.NameNotFoundException{
        Intent launch=pm.getLaunchIntentForPackage(pkg);
        if(launch!=null){
            ResolveInfo activity=pm.resolveActivity(launch,0);
            if(activity!=null&&activity.activityInfo!=null){
                Drawable icon=activity.loadIcon(pm);
                if(icon!=null)return icon;
            }
        }
        return pm.getApplicationIcon(pkg);
    }
    private static Bitmap render(Drawable source,int px){
        if(source==null)return null;
        Drawable.ConstantState state=source.getConstantState();
        Drawable drawable=state==null?source:state.newDrawable().mutate();
        Rect old=new Rect(drawable.getBounds());
        Bitmap bitmap=Bitmap.createBitmap(px,px,Bitmap.Config.ARGB_8888);
        try{
            int w=drawable.getIntrinsicWidth(),h=drawable.getIntrinsicHeight();
            if(w<=0||h<=0){w=px;h=px;}
            float factor=Math.min(px/(float)w,px/(float)h);
            int width=Math.max(1,Math.round(w*factor)),height=Math.max(1,Math.round(h*factor));
            drawable.setBounds((px-width)/2,(px-height)/2,(px+width)/2,(px+height)/2);
            drawable.draw(new Canvas(bitmap));
            return bitmap;
        }finally{drawable.setBounds(old);}
    }
}
