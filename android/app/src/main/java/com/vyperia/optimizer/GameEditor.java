package com.vyperia.optimizer;

import android.app.AlertDialog;
import android.content.res.ColorStateList;
import android.graphics.Point;
import android.os.Build;
import android.text.Editable;
import android.text.InputType;
import android.text.TextWatcher;
import android.view.Display;
import android.view.WindowManager;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import java.util.function.BiConsumer;

final class GameEditor {
    private final MainActivity ui;
    private final Point size;
    private final EditText percent, width, height, fps;
    private final CheckBox usePixels, activate;
    private final LinearLayout relative, exact;
    private final TextView preview;
    private final Point converted = new Point();
    private String convertedScale;

    GameEditor(MainActivity ui, OptimizerState.App app, String mode, GameTuning current, BiConsumer<GameTuning, Boolean> apply) {
        this.ui = ui;
        size = displaySize(ui);
        LinearLayout form = ui.column();
        form.setPadding(ui.dp(22), ui.dp(12), ui.dp(22), ui.dp(10));
        ui.appIdentity(form, app.pkg(), app.name, dimensions(size.x, size.y) + " display \u00b7 " + DeviceOptions.title(mode) + " mode");
        ui.gap(form, 8);
        usePixels = check("Enter width and height in pixels", false);
        if (size.x > 0 && size.y > 0) ui.push(form, usePixels);

        relative = ui.column();
        percent = field(relative, "Resolution (%)", current.percent(), false);
        ui.gap(relative, 8);
        ui.push(relative, ui.button("Resolution presets", false, () -> {
            String[] list = {"100%", "85%", "75%", "60%", "50%", "30%", "25%", "10%", "1%"};
            ui.singles("Resolution presets", list, value -> set(percent, value.substring(0, value.length() - 1)));
        }));
        ui.push(form, relative);

        exact = ui.column();
        width = field(exact, "Width (px)", Integer.toString(current.pixels(size.x)), true);
        ui.gap(exact, 8);
        height = field(exact, "Height (px)", Integer.toString(current.pixels(size.y)), true);
        ui.gap(exact, 6);
        ui.push(exact, ui.text("Vyperia fits the game inside those dimensions and keeps its aspect ratio.",
                12, ui.muted, false));
        ui.push(form, exact);
        exact.setVisibility(android.view.View.GONE);
        usePixels.setOnCheckedChangeListener((box, checked) -> switchInput(checked));

        ui.gap(form, 12);
        fps = field(form, "FPS cap (0 for no cap)", Integer.toString(current.fps), true);
        ui.gap(form, 8);
        ui.push(form, ui.button("FPS presets", false, () -> {
            String[] list = {"0", "24", "30", "40", "45", "60", "72", "90", "120", "144", "165", "240"};
            ui.singles("FPS presets · 0 for no cap", list, value -> set(fps, value));
        }));
        activate = check("Activate Custom Game Mode", true);
        if (!mode.equals("custom")) ui.push(form, activate);
        ui.gap(form, 8);
        preview = ui.text("", 14, ui.text, true);
        ui.push(form, preview);
        ui.gap(form, 6);
        ui.push(form, ui.text("The pixel size is a fullscreen estimate. Reopen the game after applying. A cap cannot raise a game's FPS.",
                12, ui.muted, false));

        TextWatcher changes = new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence value, int start, int count, int after) { }
            @Override public void onTextChanged(CharSequence value, int start, int before, int count) { updatePreview(); }
            @Override public void afterTextChanged(Editable value) { }
        };
        for (EditText input : new EditText[]{percent, width, height, fps}) input.addTextChangedListener(changes);

        ScrollView scroll = new ScrollView(ui);
        scroll.setFillViewport(true);
        scroll.addView(form);
        form.setFocusableInTouchMode(true);
        form.requestFocus();
        AlertDialog dialog = new AlertDialog.Builder(ui).setTitle(app.name + " \u00b7 Resolution and FPS").setView(scroll)
                .setNegativeButton("Cancel", null).setPositiveButton("Review", null).create();
        dialog.getWindow().setSoftInputMode(WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE
                | WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_HIDDEN);
        dialog.show();
        ui.styleDialog(dialog);
        updatePreview();
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(view -> {
            GameTuning next;
            try { next = read(); }
            catch (IllegalArgumentException e) {
                preview.setText(e.getMessage());
                scroll.smoothScrollTo(0, preview.getBottom());
                return;
            }
            dialog.dismiss();
            apply.accept(next, activate.isChecked());
        });
    }

    private String describe(GameTuning tuning) {
        if (size.x <= 0 || size.y <= 0) return tuning.summary();
        int w = size.x, h = size.y;
        if (usePixels.isChecked() && (w > h) != (target(width) > target(height))) { w = size.y; h = size.x; }
        return tuning.summary() + "\nAbout " + dimensions(tuning.pixels(w), tuning.pixels(h));
    }

    private EditText field(LinearLayout box, String label, String initial, boolean whole) {
        ui.push(box, ui.text(label, 13, ui.muted, true));
        ui.gap(box, 5);
        EditText input = ui.searchField(label, label, initial);
        input.setInputType(InputType.TYPE_CLASS_NUMBER | (whole ? 0 : InputType.TYPE_NUMBER_FLAG_DECIMAL));
        input.setSelectAllOnFocus(true);
        ui.push(box, input);
        return input;
    }

    private CheckBox check(String label, boolean selected) {
        CheckBox box = new CheckBox(ui);
        box.setText(label);
        box.setTextColor(ui.text);
        box.setButtonTintList(ColorStateList.valueOf(ui.accentColor()));
        box.setChecked(selected);
        return box;
    }

    private GameTuning read() {
        GameTuning value = new GameTuning(text(fps), renderScale(usePixels.isChecked()));
        if (size.x > 0 && size.y > 0 && (value.pixels(size.x) == 0 || value.pixels(size.y) == 0))
            throw new IllegalArgumentException("That percentage is too small to render one pixel on this display.");
        return value;
    }

    private String renderScale(boolean pixels) {
        if (!pixels) return GameTuning.fromPercent(text(percent));
        int w = target(width), h = target(height);
        if (convertedScale != null && converted.x == w && converted.y == h) return convertedScale;
        return GameTuning.fit(size.x, size.y, w, h);
    }

    private void switchInput(boolean pixels) {
        try {
            GameTuning old = new GameTuning("0", renderScale(!pixels));
            if (pixels) {
                converted.set(old.pixels(size.x), old.pixels(size.y));
                convertedScale = old.scale;
                set(width, Integer.toString(converted.x));
                set(height, Integer.toString(converted.y));
            } else set(percent, old.percent());
        } catch (IllegalArgumentException ignored) { }
        relative.setVisibility(pixels ? android.view.View.GONE : android.view.View.VISIBLE);
        exact.setVisibility(pixels ? android.view.View.VISIBLE : android.view.View.GONE);
        updatePreview();
    }

    private void updatePreview() {
        try { preview.setText(describe(read())); }
        catch (IllegalArgumentException e) { preview.setText(e.getMessage()); }
    }

    private static Point displaySize(MainActivity ui) {
        Point size = new Point();
        if (Build.VERSION.SDK_INT >= 30) {
            android.graphics.Rect bounds = ui.getWindowManager().getMaximumWindowMetrics().getBounds();
            size.set(bounds.width(), bounds.height());
        } else {
            Display screen = ui.getWindowManager().getDefaultDisplay();
            if (screen != null) screen.getRealSize(size);
        }
        return size;
    }

    private static String dimensions(int width, int height) {
        if (width <= 0 || height <= 0) return "Size unavailable";
        return width + " × " + height + " px";
    }
    private static String text(EditText input) { return input.getText().toString(); }
    private static int target(EditText input) {
        return DeviceOptions.integer(text(input), 1, Integer.MAX_VALUE, "Enter positive whole pixel dimensions.");
    }
    private static void set(EditText input, String value) { input.setText(value); input.setSelection(value.length()); }
}
