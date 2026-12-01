package net.majdata.majdataplay.androidcontroller;

import android.os.Build;
import android.view.View;
import android.view.Window;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.view.WindowManager;

/** Full-screen policy for the output-only Presentation, never the phone's UI. */
final class ExternalDisplayWindow {
    private static final int LEGACY_LAYOUT = View.SYSTEM_UI_FLAG_LAYOUT_STABLE
            | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION;
    private static final int LEGACY_IMMERSIVE = LEGACY_LAYOUT | View.SYSTEM_UI_FLAG_FULLSCREEN
            | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY;
    private final Window window;
    private final View content;
    private final Runnable refresh = this::apply;
    private Api30 api30;
    private boolean running;

    ExternalDisplayWindow(Window window, View content) {
        this.window = window;
        this.content = content;
    }

    void start() {
        if (running) return;
        running = true;
        content.setFitsSystemWindows(false);
        // This window contains only the game surface. Do not turn external-display
        // bar/cutout insets into padding on that surface, even when bars reappear.
        content.setOnApplyWindowInsetsListener((view, insets) -> {
            if (Build.VERSION.SDK_INT >= 30) return WindowInsets.CONSUMED;
            WindowInsets remaining = insets.consumeSystemWindowInsets().consumeStableInsets();
            return Build.VERSION.SDK_INT >= 28 ? remaining.consumeDisplayCutout() : remaining;
        });
        if (Build.VERSION.SDK_INT >= 30) api30 = new Api30(window);
        else window.getDecorView().setOnSystemUiVisibilityChangeListener(visibility -> {
            // Immersive sticky handles temporary user swipes. Only repair a lost
            // layout policy, not every visibility event (which could cause a loop).
            if ((visibility & LEGACY_LAYOUT) != LEGACY_LAYOUT) schedule();
        });
        apply();
    }

    void schedule() {
        if (!running) return;
        View decor = window.getDecorView();
        decor.removeCallbacks(refresh);
        decor.post(refresh);
    }

    private void apply() {
        if (!running) return;
        WindowManager.LayoutParams attrs = window.getAttributes();
        WindowManager.LayoutParams previous = new WindowManager.LayoutParams();
        previous.copyFrom(attrs);
        attrs.width = attrs.height = WindowManager.LayoutParams.MATCH_PARENT;
        attrs.flags |= WindowManager.LayoutParams.FLAG_FULLSCREEN
                | WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN;
        attrs.flags &= ~WindowManager.LayoutParams.FLAG_FORCE_NOT_FULLSCREEN;
        // Preserve FLAG_NOT_FOCUSABLE: the phone must keep Unity/USB keyboard
        // focus. Expanding the window frame must not depend on owning bar control.
        if (Build.VERSION.SDK_INT >= 30) {
            attrs.setFitInsetsTypes(0);
            attrs.setFitInsetsSides(0);
            attrs.setFitInsetsIgnoringVisibility(false);
            attrs.layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS;
        } else if (Build.VERSION.SDK_INT >= 28) {
            attrs.layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
        }
        // No per-frame relayout, physical-size override, or FLAG_LAYOUT_NO_LIMITS:
        // let Android keep this window inside its own display's logical bounds.
        if (previous.copyFrom(attrs) != 0) window.setAttributes(attrs);
        View decor = window.getDecorView();
        decor.setPadding(0, 0, 0, 0);
        content.setPadding(0, 0, 0, 0);
        if (api30 != null) api30.apply();
        else if (decor.getSystemUiVisibility() != LEGACY_IMMERSIVE)
            decor.setSystemUiVisibility(LEGACY_IMMERSIVE);
        if (decor.isAttachedToWindow()) decor.requestApplyInsets();
    }

    void stop() {
        running = false;
        window.getDecorView().removeCallbacks(refresh);
        content.setOnApplyWindowInsetsListener(null);
        if (api30 != null) { api30.stop(); api30 = null; }
        else window.getDecorView().setOnSystemUiVisibilityChangeListener(null);
    }

    String diagnostics() {
        View decor = window.getDecorView();
        WindowInsets insets = decor.getRootWindowInsets();
        String result = "window=" + decor.getWidth() + "x" + decor.getHeight()
                + " content=" + content.getWidth() + "x" + content.getHeight();
        if (insets == null) return result + " insets=pending";
        if (Build.VERSION.SDK_INT >= 30) return result + Api30.diagnostics(insets);
        return result + " insets=" + insets.getSystemWindowInsetLeft() + ","
                + insets.getSystemWindowInsetTop() + "," + insets.getSystemWindowInsetRight()
                + "," + insets.getSystemWindowInsetBottom();
    }

    /** Keep Android 11-only listener types out of initialization on Android 8/9/10. */
    private static final class Api30 {
        private final Window window;
        private WindowInsetsController controller;
        private final WindowInsetsController.OnControllableInsetsChangedListener listener = (control, types) -> {
            int bars = types & WindowInsets.Type.systemBars();
            if (bars != 0) control.hide(bars);
        };

        Api30(Window window) { this.window = window; }

        void apply() {
            window.setDecorFitsSystemWindows(false);
            WindowInsetsController current = window.getInsetsController();
            if (current != controller) {
                stop();
                controller = current;
                if (controller != null) controller.addOnControllableInsetsChangedListener(listener);
            }
            if (controller != null) {
                controller.setSystemBarsBehavior(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);
                controller.hide(WindowInsets.Type.systemBars());
            }
        }

        void stop() {
            if (controller != null) controller.removeOnControllableInsetsChangedListener(listener);
            controller = null;
        }

        static String diagnostics(WindowInsets insets) {
            return " bars=" + insets.getInsets(WindowInsets.Type.systemBars())
                    + " reservedBars=" + insets.getInsetsIgnoringVisibility(WindowInsets.Type.systemBars())
                    + " cutout=" + insets.getInsets(WindowInsets.Type.displayCutout());
        }
    }
}
