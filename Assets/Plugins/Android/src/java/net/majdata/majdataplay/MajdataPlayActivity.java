package net.majdata.majdataplay;

import android.app.Activity;
import android.content.Intent;
import android.content.res.Configuration;
import android.net.Uri;
import android.os.Bundle;
import android.view.KeyEvent;
import android.view.Surface;

import com.unity3d.player.UnityPlayer;
import com.unity3d.player.UnityPlayerActivity;
import com.unity3d.player.UnityPlayerForActivityOrService;

import net.majdata.majdataplay.androidcontroller.AndroidControllerActivityDelegate;
import net.majdata.majdataplay.runtime.SystemCAImporter;

public class MajdataPlayActivity extends UnityPlayerActivity
{
    static CSharpOnNewIntentCallback onNewIntentCallbackProxy;
    static CSharpOnActivityResultCallback onActivityResultCallbackProxy;
    static CSharpOnDispatchKeyEventCallback onDispatchKeyEventCallbackProxy;
    static Activity currentActivity;
    /** The Android USB controller session owned by this Activity, or null while the feature is off. */
    private AndroidControllerActivityDelegate androidController;
    @Override
    protected void onCreate(Bundle savedInstanceState)
    {
        currentActivity = this;
        super.onCreate(savedInstanceState);
        SystemCAImporter.tryInit(getApplicationContext());
        // Null unless Unity enabled the feature in this process, for example before an Activity recreation.
        androidController = AndroidControllerActivityDelegate.attachIfEnabled(this);
    }
    @Override
    protected void onNewIntent(Intent intent)
    {
        super.onNewIntent(intent);

        setIntent(intent);
        if (onNewIntentCallbackProxy != null)
        {
            onNewIntentCallbackProxy.OnNewIntent(intent);
        }
    }
    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data)
    {
        super.onActivityResult(requestCode, resultCode, data);
        if (onActivityResultCallbackProxy != null)
        {
            onActivityResultCallbackProxy.OnActivityResult(requestCode, resultCode, data);
        }
    }
    @Override
    public boolean dispatchKeyEvent(KeyEvent event)
    {
        if (androidController == null)
        {
            // The Android USB controller feature is off: the stock key path.
            if (onDispatchKeyEventCallbackProxy != null)
            {
                onDispatchKeyEventCallbackProxy.OnDispatchKeyEvent(event.getAction(), event.getKeyCode());
            }

            return super.dispatchKeyEvent(event);
        }
        if (androidController.dispatchKeyEvent(event))
        {
            return true;
        }
        // The managed keyboard proxy is static and follows the current Activity only: a late key event of a
        // replaced Activity must never clear a key pressed on its replacement.
        if (onDispatchKeyEventCallbackProxy != null && currentActivity == this)
        {
            onDispatchKeyEventCallbackProxy.OnDispatchKeyEvent(event.getAction(), event.getKeyCode());
        }

        return super.dispatchKeyEvent(event);
    }
    @Override
    public void onBackPressed()
    {
        if (androidController != null && androidController.onBackPressed())
        {
            return;
        }
        super.onBackPressed();
    }
    @Override
    protected void onResume()
    {
        super.onResume();
        if (androidController != null)
        {
            androidController.onResume();
        }
    }
    @Override
    protected void onPause()
    {
        if (androidController != null)
        {
            androidController.onPause();
        }
        super.onPause();
    }
    @Override
    public void onWindowFocusChanged(boolean hasFocus)
    {
        super.onWindowFocusChanged(hasFocus);
        if (androidController != null)
        {
            androidController.onWindowFocusChanged(hasFocus);
        }
    }
    @Override
    public void onConfigurationChanged(Configuration newConfig)
    {
        super.onConfigurationChanged(newConfig);
        if (androidController != null)
        {
            androidController.onConfigurationChanged();
        }
    }
    @Override
    protected void onDestroy()
    {
        // Stop the controller session while the engine still runs; its retired external surfaces stay valid.
        AndroidControllerActivityDelegate controller = androidController;
        androidController = null;
        if (controller != null)
        {
            controller.detach();
        }
        // Destroys the Unity player.
        super.onDestroy();
        // Only now can no engine thread render into a retired external surface of this Activity.
        AndroidControllerActivityDelegate.finishDestroy(this);
        if (currentActivity == this)
        {
            currentActivity = null;
        }
    }
    public static Activity getCurrentActivity()
    {
        return currentActivity;
    }
    /**
     * Installs or removes the Android USB controller session of this Activity. Called by the session on the UI thread
     * when Unity switches the feature on or off.
     * @param controller The session, or null to restore the stock Activity behavior.
     */
    public void setAndroidController(AndroidControllerActivityDelegate controller)
    {
        androidController = controller;
    }
    /**
     * Moves Unity's primary output to an external surface, or back to the phone with null.
     * Only called on the Android UI thread at external surface attach and detach.
     * @param surface The external surface, or null for the phone.
     * @return True when this Activity's player accepted the change.
     */
    public boolean displaySurface(Surface surface)
    {
        return mUnityPlayer.displayChanged(0, surface);
    }
    /**
     * Confirms that this Activity's own Unity player ran the surface route change it queued. Only called on the
     * Android UI thread.
     * @param onConfirmed Runs on the UI thread after this player's UnityMain Looper ran the change; never runs once
     *                    this Activity is finishing or destroyed.
     */
    public void confirmDisplayRoute(Runnable onConfirmed)
    {
        final UnityPlayerForActivityOrService player = mUnityPlayer;
        if (player == null)
        {
            return;
        }
        AndroidControllerActivityDelegate.confirmRoute(this, player::invokeOnMainThread, onConfirmed);
    }
    public static void registerOnNewIntentCallback(CSharpOnNewIntentCallback callback)
    {
        if (onNewIntentCallbackProxy == null)
        {
            onNewIntentCallbackProxy = callback;
        }
    }
    public static void registerOnActivityResultCallback(CSharpOnActivityResultCallback callback)
    {
        if (onActivityResultCallbackProxy == null) {
            onActivityResultCallbackProxy = callback;
        }
    }
    public static void registerDispatchKeyEventCallback(CSharpOnDispatchKeyEventCallback callback)
    {
        if (onDispatchKeyEventCallbackProxy == null) {
            onDispatchKeyEventCallbackProxy = callback;
        }
    }
}
