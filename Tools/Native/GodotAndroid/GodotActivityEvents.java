// SPDX-License-Identifier: GPL-3.0-only
package net.majdata.majdataplay;

import android.app.Activity;
import android.util.Log;
import android.graphics.Matrix;
import android.graphics.Rect;
import android.view.MotionEvent;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import org.godotengine.godot.Godot;
import org.godotengine.godot.GodotActivity;
import org.godotengine.godot.GodotRenderView;

/** Connects the project's existing activity callbacks to the Godot runtime. */
public final class GodotActivityEvents
{
    /** Layout and touch callbacks run on the Android UI thread. */
    private static final Matrix touchTransform = new Matrix();
    private static final int[] origin = new int[2];
    private static boolean scaled;

    /** The UI thread alone installs and removes this observer. */
    private static final android.view.View.OnLayoutChangeListener onLayout = (view, l, t, r, b, oldL, oldT, oldR, oldB) ->
        publishLayout(r - l, b - t);

    /** Publishes the native view size independently from its deliberately smaller surface. */
    private static native void publishLayout(int width, int height);

    /** Publishes the contact radius that Godot's touch events leave out. */
    private static native void publishRadius(int pointer, float radius);

    private GodotActivityEvents()
    {
    }

    /** Called from onCreate before Godot starts the managed player. */
    static void install()
    {
        System.loadLibrary("majdata_android");
        scaled = false;
        publishLayout(0, 0);
        MajdataPlayActivity.registerOnNewIntentCallback(intent -> enqueue(-1, 0, intent));
        MajdataPlayActivity.registerOnActivityResultCallback(GodotActivityEvents::enqueue);
    }

    /**
     * A new intent can arrive before onResume. Entering Mono on Android's main
     * thread here can block the resume needed by a suspended engine thread.
     * Let Godot retain the Java reference until its render thread can dispatch it.
     */
    private static void enqueue(int request, int result, Object intent)
    {
        Activity activity = MajdataPlayActivity.getCurrentActivity();
        if (!(activity instanceof GodotActivity))
        {
            return;
        }
        Godot godot = ((GodotActivity)activity).getGodot();
        if (godot != null)
        {
            godot.runOnRenderThread(() -> {
                if (activity == MajdataPlayActivity.getCurrentActivity())
                {
                    deliver(request, result, intent);
                }
            });
        }
    }

    /** Applies a size selected by MajAndroidDisplayResolution to the live Godot surface. */
    public static void requestSize(int width, int height, boolean fixed)
    {
        Activity activity = MajdataPlayActivity.getCurrentActivity();
        if (!(activity instanceof GodotActivity))
        {
            return;
        }
        activity.runOnUiThread(() -> {
            if (activity != MajdataPlayActivity.getCurrentActivity() || activity.isFinishing() || activity.isDestroyed())
            {
                return;
            }
            Godot godot = ((GodotActivity)activity).getGodot();
            GodotRenderView render = godot == null ? null : godot.getRenderView();
            SurfaceView view = render == null ? null : render.getView();
            if (view == null)
            {
                return;
            }
            SurfaceHolder holder = view.getHolder();
            view.removeOnLayoutChangeListener(onLayout);
            scaled = fixed;
            if (fixed)
            {
                publishLayout(view.getWidth(), view.getHeight());
                view.addOnLayoutChangeListener(onLayout);
                holder.setFixedSize(width, height);
            }
            else
            {
                holder.setSizeFromLayout();
                publishLayout(0, 0);
            }
            Log.i("MajdataDisplay", "View " + view.getWidth() + "x" + view.getHeight()
                + ", requested " + width + "x" + height + ", fixed=" + fixed);
        });
    }

    /**
     * Godot receives view-space pixels but normalizes them against its Android surface.
     * Copy the event only for a reduced surface, preserving all pointers and historical samples.
     */
    static MotionEvent surfaceTouch(GodotActivity activity, MotionEvent original)
    {
        for (int i = 0; i < original.getPointerCount(); i++)
        {
            // The original panel reads the length of a vector that holds both half axes.
            double diameter = Math.hypot(original.getTouchMajor(i), original.getTouchMinor(i));
            publishRadius(original.getPointerId(i), (float)(diameter / 2));
        }
        if (!scaled)
        {
            return original;
        }
        Godot godot = activity.getGodot();
        GodotRenderView render = godot == null ? null : godot.getRenderView();
        SurfaceView view = render == null ? null : render.getView();
        if (view == null || view.getWidth() <= 0 || view.getHeight() <= 0)
        {
            return original;
        }
        Rect buffer = view.getHolder().getSurfaceFrame();
        if (buffer.isEmpty() || (buffer.width() == view.getWidth() && buffer.height() == view.getHeight()))
        {
            return original;
        }
        view.getLocationInWindow(origin);
        touchTransform.setScale((float)buffer.width() / view.getWidth(), (float)buffer.height() / view.getHeight(),
            origin[0], origin[1]);
        MotionEvent event = MotionEvent.obtain(original);
        event.transform(touchTransform);
        return event;
    }

    /** The native host takes a global reference before the callback returns. */
    private static native void deliver(int requestCode, int resultCode, Object intent);
}
