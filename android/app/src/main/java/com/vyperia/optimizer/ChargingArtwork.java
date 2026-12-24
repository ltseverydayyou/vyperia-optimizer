package com.vyperia.optimizer;

import android.animation.ValueAnimator;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RectF;
import android.graphics.Typeface;
import android.os.BatteryManager;
import android.os.Build;
import android.os.SystemClock;
import android.view.View;
import android.view.animation.LinearInterpolator;
import java.util.Locale;

/**
 * An original vector illustration driven by battery broadcasts.
 * The orbit outside the gauge carries a signal, not a second progress reading.
 */
final class ChargingArtwork extends View {
    private static final float SIZE = 144f;
    private static final float CX = 72f, CY = 67f;
    private static final float START = 132f, SWEEP = 276f;
    private final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF gauge = new RectF(25, 20, 119, 114);
    private final RectF shell = new RectF(36, 44, 108, 91);
    private final Path backbone = new Path(), housing = new Path(), bolt = new Path();
    private final Typeface numberFace = Typeface.create("sans-serif-condensed", Typeface.BOLD);
    private final Typeface smallFace = Typeface.create("sans-serif-medium", Typeface.NORMAL);
    private final int accent, foreground, muted;
    private final boolean allowMotion;
    private ValueAnimator animator;
    private boolean registered, charging, powered, full, aggregateVisible = true;
    private int percent = -1;
    private String amount = "--", state = "BATTERY";
    private float phase;
    private long lastFrame;
    private final BroadcastReceiver receiver = new BroadcastReceiver() {
        @Override public void onReceive(Context context, Intent intent) { updateBattery(intent); }
    };

    ChargingArtwork(Context context, int accent, int foreground, int muted, boolean motionEnabled) {
        super(context);
        this.accent = accent;
        this.foreground = foreground;
        this.muted = muted;
        allowMotion = motionEnabled;
        setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_YES);
        setFocusable(false);
        // PCB-like traces terminate in three small pads on each side.
        backbone.moveTo(6, 48); backbone.lineTo(17, 48); backbone.lineTo(23, 42);
        backbone.moveTo(6, 60); backbone.lineTo(13, 60); backbone.lineTo(17, 56);
        backbone.moveTo(6, 92); backbone.lineTo(17, 92); backbone.lineTo(24, 99);
        backbone.moveTo(138, 48); backbone.lineTo(127, 48); backbone.lineTo(121, 42);
        backbone.moveTo(138, 60); backbone.lineTo(131, 60); backbone.lineTo(127, 56);
        backbone.moveTo(138, 92); backbone.lineTo(127, 92); backbone.lineTo(120, 99);
        // Custom chamfered power module; unlike a generic rounded card.
        housing.moveTo(42, 44); housing.lineTo(99, 44); housing.lineTo(108, 53);
        housing.lineTo(108, 83); housing.lineTo(100, 91); housing.lineTo(44, 91);
        housing.lineTo(36, 83); housing.lineTo(36, 51); housing.close();
        bolt.moveTo(75, 4); bolt.lineTo(65, 16); bolt.lineTo(70, 16);
        bolt.lineTo(68, 23); bolt.lineTo(80, 10); bolt.lineTo(74, 10); bolt.close();
        describe();
    }

    private static int withAlpha(int c, int alpha) {
        return Color.argb(Math.max(0, Math.min(255, alpha)), Color.red(c), Color.green(c), Color.blue(c));
    }

    private void updateBattery(Intent intent) {
        if (intent == null || !Intent.ACTION_BATTERY_CHANGED.equals(intent.getAction())) return;
        int level = intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1);
        int scale = intent.getIntExtra(BatteryManager.EXTRA_SCALE, 0);
        percent = level < 0 || scale <= 0 ? -1 : Math.max(0, Math.min(100, Math.round(100f * level / scale)));
        powered = intent.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0;
        int status = intent.getIntExtra(BatteryManager.EXTRA_STATUS, BatteryManager.BATTERY_STATUS_UNKNOWN);
        full = powered && (status == BatteryManager.BATTERY_STATUS_FULL || percent == 100);
        charging = powered && status == BatteryManager.BATTERY_STATUS_CHARGING && !full;
        amount = percent < 0 ? "--" : String.format(Locale.US, "%d%%", percent);
        state = full ? "FULL" : charging ? "CHARGING" : powered ? "PLUGGED IN" : "BATTERY";
        describe();
        syncAnimation();
        invalidate();
    }

    private void describe() {
        setContentDescription((percent >= 0 ? "Battery " + percent + " percent, " : "Battery level unavailable, ")
                + (full ? "fully charged" : charging ? "charging" : powered ? "plugged in, not charging" : "not charging"));
    }

    @Override protected void onAttachedToWindow() {
        super.onAttachedToWindow();
        if (!registered) {
            IntentFilter filter = new IntentFilter(Intent.ACTION_BATTERY_CHANGED);
            try {
                Intent sticky = Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU
                        ? getContext().registerReceiver(receiver, filter, Context.RECEIVER_NOT_EXPORTED)
                        : getContext().registerReceiver(receiver, filter);
                registered = true;
                updateBattery(sticky);
            } catch (SecurityException ignored) {
                // Unknown level is deliberately indicated if an OEM blocks the broadcast.
            }
        }
        syncAnimation();
    }

    @Override protected void onDetachedFromWindow() {
        stopAnimation();
        if (registered) {
            registered = false;
            try { getContext().unregisterReceiver(receiver); } catch (IllegalArgumentException ignored) {}
        }
        super.onDetachedFromWindow();
    }

    @Override public void onVisibilityAggregated(boolean visible) {
        super.onVisibilityAggregated(visible);
        aggregateVisible = visible;
        syncAnimation();
    }

    @Override protected void onWindowVisibilityChanged(int visibility) {
        super.onWindowVisibilityChanged(visibility);
        syncAnimation();
    }

    private boolean canAnimate() {
        return allowMotion && charging && isAttachedToWindow() && isShown()
                && aggregateVisible && getWindowVisibility() == VISIBLE && ValueAnimator.areAnimatorsEnabled();
    }

    private void syncAnimation() {
        if (!canAnimate()) {
            stopAnimation();
            return;
        }
        if (animator != null) return;
        animator = ValueAnimator.ofFloat(0, 1);
        animator.setDuration(2700);
        animator.setRepeatCount(ValueAnimator.INFINITE);
        animator.setInterpolator(new LinearInterpolator());
        lastFrame = 0;
        animator.addUpdateListener(value -> {
            if (!canAnimate()) {
                // Avoid cancelling/re-entrant callbacks from inside the animation listener.
                post(this::syncAnimation);
                return;
            }
            long now = SystemClock.uptimeMillis();
            if (now - lastFrame < 33) return;
            lastFrame = now;
            phase = (Float) value.getAnimatedValue();
            invalidate();
        });
        animator.start();
    }

    private void stopAnimation() {
        if (animator != null) {
            animator.removeAllUpdateListeners();
            animator.cancel();
            animator = null;
        }
        if (phase != 0) { phase = 0; invalidate(); }
    }

    private void stroke(int c, float width) {
        p.setColor(c); p.setStyle(Paint.Style.STROKE); p.setStrokeWidth(width);
        p.setStrokeCap(Paint.Cap.ROUND); p.setStrokeJoin(Paint.Join.ROUND);
    }

    private void fill(int c) {
        p.setColor(c); p.setStyle(Paint.Style.FILL);
    }

    private void pad(Canvas c, float x, float y, int color, float r) {
        fill(color); c.drawCircle(x,y,r,p);
    }

    private void line(Canvas c, float x1, float y1, float x2, float y2, int color, float width) {
        stroke(color, width); c.drawLine(x1,y1,x2,y2,p);
    }

    private void signal(Canvas c, float x1, float y1, float x2, float y2, float t, int color) {
        float x = x1 + (x2-x1)*t, y = y1 + (y2-y1)*t;
        pad(c, x,y, withAlpha(color, 44), 4f);
        pad(c, x,y, color, 1.65f);
    }

    @Override protected void onDraw(Canvas c) {
        super.onDraw(c);
        float s = Math.min(getWidth(), getHeight()) / SIZE;
        if (s <= 0f) return;
        c.save();
        c.translate((getWidth() - SIZE*s)/2f, (getHeight() - SIZE*s)/2f);
        c.scale(s,s);
        int active = accent;
        // The entire vector is comfortably legible at 130 dp; no bitmaps or GPU effects.
        fill(withAlpha(accent, charging ? 13 : 7)); c.drawCircle(CX, CY, 54,p);
        stroke(withAlpha(muted, 65), .85f); c.drawPath(backbone,p);
        for (int i=0;i<3;i++) {
            float y = i==0?48:i==1?60:92;
            int color = withAlpha(i==0 && powered ? active : muted, i==0 && powered ? 175 : 95);
            pad(c, 6,y,color,1.8f); pad(c,138,y,color,1.8f);
        }
        stroke(withAlpha(muted, 84), 1.3f);
        c.drawArc(gauge, START, SWEEP, false,p);
        // Subtle engineering index marks, distinct from the main progress ring.
        for(int i=0; i<=12; i++) {
            double theta = Math.toRadians(START + SWEEP*i/12f);
            float ct=(float)Math.cos(theta), st=(float)Math.sin(theta);
            float r0=i%3==0?53:54, r1=i%3==0?58:56;
            line(c,CX+r0*ct,CY+r0*st,CX+r1*ct,CY+r1*st,
                    withAlpha(muted, i%3==0?110:52),i%3==0?1.15f:.7f);
        }
        if(percent>=0) {
            float sweep = SWEEP*percent/100f;
            stroke(withAlpha(active, powered ? 52 : 30), 7.4f);
            c.drawArc(gauge,START,sweep,false,p);
            stroke(active,3.8f);
            c.drawArc(gauge,START,sweep,false,p);
            double end = Math.toRadians(START+sweep);
            float x=CX+47*(float)Math.cos(end),y=CY+47*(float)Math.sin(end);
            pad(c,x,y,withAlpha(active,80),4.6f);pad(c,x,y,foreground,1.8f);
        }
        fill(withAlpha(accent,14)); c.drawPath(housing,p);
        stroke(withAlpha(muted,86),.85f);c.drawPath(housing,p);
        // Edge pads and connectors reinforce the tiny hardware illustration.
        fill(withAlpha(accent,125));
        c.drawRoundRect(68,39,76,43,1,1,p);
        for(int i=0;i<4;i++) {
            line(c,41+i*5,94,41+i*5,97,withAlpha(muted,90),1);
            line(c,89+i*4,94,89+i*4,97,withAlpha(muted,90),1);
        }
        if (powered) {
            fill(withAlpha(active, 28));c.drawCircle(CX,13,11,p);
            fill(active);c.drawPath(bolt,p);
            if (charging && animator != null) {
                // Energy packets trace the input circuit; actual battery gauge never animates.
                float t=phase;
                signal(c,6,48,17,48,t,active);
                signal(c,138,48,127,48,t,active);
                signal(c,17,48,23,42,(t+.63f)%1f,active);
                signal(c,127,48,121,42,(t+.63f)%1f,active);
                float pulse=(float)(.5+.5*Math.sin(t*Math.PI*2));
                stroke(withAlpha(active,(int)(32+96*pulse)),1.0f);
                c.drawCircle(CX,13,10+4*pulse,p);
            }
        } else {
            // Reserve a small, static legend mark when disconnected.
            line(c,67,13,77,13,withAlpha(muted,140),1.2f);
            pad(c,72,13,withAlpha(muted,200),2f);
        }
        fill(foreground); p.setTypeface(numberFace); p.setTextAlign(Paint.Align.CENTER); p.setTextSize(25);
        c.drawText(amount, CX,76,p);
        fill(powered ? active : muted); p.setTypeface(smallFace);p.setTextSize(8.7f);
        c.drawText(state, CX,130,p);
        c.restore();
    }
}
