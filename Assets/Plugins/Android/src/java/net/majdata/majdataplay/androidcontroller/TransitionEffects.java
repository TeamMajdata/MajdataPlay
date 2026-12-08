package net.majdata.majdataplay.androidcontroller;

import android.animation.Animator;
import android.animation.AnimatorListenerAdapter;
import android.animation.ValueAnimator;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Rect;
import android.graphics.drawable.ColorDrawable;
import android.os.Build;
import android.os.Handler;
import android.util.Log;
import android.view.Surface;
import android.view.SurfaceControl;
import android.view.View;
import android.view.animation.LinearInterpolator;

/**
 * The Android parts of {@link TransitionFade}: its animator, its timer and the two effects. A window drawn by the view
 * system receives a black {@link ColorDrawable} in its root's {@code ViewOverlay}, which has no input channel, focus or
 * accessibility node. The direct external route, whose anchor surface sits above its window, receives a disposable
 * child layer of that anchor above the game layer, holding one small black buffer scaled over the anchor. Neither
 * effect touches the game view, the window or the game layer. UI thread only.
 */
final class TransitionEffects {
    /** The log tag. */
    private static final String TAG = "ExternalDisplay";
    /** The side of the effect layer's buffer, in pixels. */
    private static final int LAYER_BUFFER_SIDE = 8;
    /** The Z order of the effect layer among the anchor's children; the game layer uses 1. */
    private static final int LAYER_Z = 2;

    private TransitionEffects() {
    }

    /**
     * Returns whether the system runs animations; the user's reduced-motion choice turns them off.
     *
     * @return False when the animator duration scale is zero on API 26 and later.
     */
    static boolean enabled() {
        return Build.VERSION.SDK_INT < 26 || ValueAnimator.areAnimatorsEnabled();
    }

    /**
     * Creates the animator that drives every fade with a linear {@link ValueAnimator}.
     *
     * @return The animator.
     */
    static TransitionFade.Animator animator() {
        return (durationMs, frame, done) -> {
            ValueAnimator animator = ValueAnimator.ofFloat(0f, 1f);
            animator.setDuration(durationMs);
            animator.setInterpolator(new LinearInterpolator());
            animator.addUpdateListener(update -> frame.at(update.getAnimatedFraction()));
            animator.addListener(new AnimatorListenerAdapter() {
                @Override
                public void onAnimationEnd(Animator ended) {
                    done.run();
                }
            });
            animator.start();
            return () -> {
                animator.removeAllUpdateListeners();
                animator.removeAllListeners();
                animator.cancel();
            };
        };
    }

    /**
     * Creates the timer of the fade watchdogs on a handler.
     *
     * @param main The UI thread handler.
     * @return The timer.
     */
    static TransitionFade.Timer timer(Handler main) {
        return new TransitionFade.Timer() {
            @Override
            public void schedule(Runnable task, long delayMs) {
                main.postDelayed(task, delayMs);
            }

            @Override
            public void cancel(Runnable task) {
                main.removeCallbacks(task);
            }
        };
    }

    /**
     * Creates a drawable effect in the overlay of a window's root view.
     *
     * @param host The root view.
     * @return The effect, or null when the view is detached or has no size.
     */
    static TransitionFade.Effect overlay(View host) {
        if (host == null || !host.isAttachedToWindow() || host.getWidth() <= 0 || host.getHeight() <= 0) {
            return null;
        }
        ColorDrawable shade = new ColorDrawable(Color.BLACK);
        shade.setBounds(0, 0, host.getWidth(), host.getHeight());
        shade.setAlpha(0);
        host.getOverlay().add(shade);
        return new TransitionFade.Effect() {
            @Override
            public void alpha(float alpha) {
                shade.setAlpha(Math.round(Math.max(0f, Math.min(1f, alpha)) * 255));
            }

            @Override
            public void dispose() {
                host.getOverlay().remove(shade);
            }
        };
    }

    /**
     * Creates a layer effect above the game layer of the direct external route.
     *
     * @param parent The anchor's surface control.
     * @param width The anchor surface width in pixels.
     * @param height The anchor surface height in pixels.
     * @return The effect, or null when the anchor is gone, has no size, or the layer could not be created.
     */
    static TransitionFade.Effect layer(SurfaceControl parent, int width, int height) {
        if (Build.VERSION.SDK_INT < 29 || parent == null || !parent.isValid() || width <= 0 || height <= 0) {
            return null;
        }
        SurfaceControl layer = null;
        Surface surface = null;
        try {
            layer = new SurfaceControl.Builder()
                .setName("MajdataPlay Display Transition")
                .setParent(parent)
                .setBufferSize(LAYER_BUFFER_SIDE, LAYER_BUFFER_SIDE)
                .setOpaque(true)
                .build();
            surface = new Surface(layer);
            Canvas canvas = surface.lockCanvas(null);
            try {
                canvas.drawColor(Color.BLACK);
            }
            finally {
                surface.unlockCanvasAndPost(canvas);
            }
            try (SurfaceControl.Transaction transaction = new SurfaceControl.Transaction()) {
                transaction.setGeometry(layer, new Rect(0, 0, LAYER_BUFFER_SIDE, LAYER_BUFFER_SIDE),
                        new Rect(0, 0, width, height), Surface.ROTATION_0)
                    .setLayer(layer, LAYER_Z)
                    .setAlpha(layer, 0f)
                    .setVisibility(layer, true)
                    .apply();
            }
            return new LayerEffect(layer, surface);
        }
        catch (RuntimeException error) {
            Log.w(TAG, "Display transition layer unavailable; switching without it", error);
            new LayerEffect(layer, surface).dispose();
            return null;
        }
    }

    /** A disposable child layer with its own black buffer. */
    private static final class LayerEffect implements TransitionFade.Effect {
        /** The layer, or null. */
        private final SurfaceControl layer;
        /** The layer's surface, or null. */
        private final Surface surface;

        /**
         * Wraps a layer.
         *
         * @param layer The layer, or null.
         * @param surface The layer's surface, or null.
         */
        LayerEffect(SurfaceControl layer, Surface surface) {
            this.layer = layer;
            this.surface = surface;
        }

        @Override
        public void alpha(float alpha) {
            if (layer == null || !layer.isValid()) {
                return;
            }
            try (SurfaceControl.Transaction transaction = new SurfaceControl.Transaction()) {
                transaction.setAlpha(layer, Math.max(0f, Math.min(1f, alpha))).apply();
            }
            catch (RuntimeException error) {
                Log.w(TAG, "Display transition layer update failed", error);
            }
        }

        @Override
        public void dispose() {
            try {
                if (layer != null && layer.isValid()) {
                    try (SurfaceControl.Transaction transaction = new SurfaceControl.Transaction()) {
                        transaction.reparent(layer, null).apply();
                    }
                }
            }
            catch (RuntimeException error) {
                Log.w(TAG, "Display transition layer already disconnected", error);
            }
            finally {
                if (surface != null) {
                    surface.release();
                }
                if (layer != null) {
                    layer.release();
                }
            }
        }
    }
}
