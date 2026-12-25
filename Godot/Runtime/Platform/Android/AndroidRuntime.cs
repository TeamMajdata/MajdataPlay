#nullable enable
#if GODOT_ANDROID
using Godot;
using MajdataPlay.Diagnostics;
using MajdataPlay.Platform.Android.Runtime;
using MajdataPlay.Platform.Android.Runtime.Bindings.Android.App;
using MajdataPlay.Platform.Android.Runtime.Bindings.Android.Content;
using MajdataPlay.Platform.Android.Runtime.Bindings.Net.Majdata.Majdataplay;
using MajdataPlay.Platform.Android.Storage;
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine;

namespace MajdataPlay.GodotPlayer.Platform.Android
{
    /// <summary>Connects the original Android activity and generated bindings to the Godot main thread.</summary>
    internal static class AndroidRuntime
    {
        /// <summary>Delivers a new launch intent to the original importer.</summary>
        internal static event EventHandler<Intent?>? OnNewIntent;

        /// <summary>Delivers document picker responses, including cancellation without a data intent.</summary>
        internal static event Action<object?, int, int, Intent?>? OnActivityResult;

        /// <summary>Gets an owned reference to the current Android activity inside a JNI attachment.</summary>
        /// <exception cref="InvalidOperationException">The activity has not been created.</exception>
        internal static Activity CurrentActivity => MajdataPlayActivity.GetCurrentActivity()
            ?? throw new InvalidOperationException("The Android activity has not been created.");

        /// <summary>Registers a callback with the host library loaded by the application class loader.</summary>
        /// <param name="listener">A C-callable method receiving a request code, result code and borrowed intent.</param>
        [DllImport("majdata_android", EntryPoint = "majdata_android_listen", CallingConvention = CallingConvention.Cdecl)]
        private static extern unsafe void Listen(delegate* unmanaged[Cdecl]<int, int, nint, void> listener);

        /// <summary>Registers the original content provider and encoder query before starting any workers.</summary>
        internal static void Initialize()
        {
            if (AndroidJNI.GetJavaVM() == 0)
            {
                MajDebug.LogWarning(nameof(AndroidRuntime), "Android did not publish the application Java VM.");
                return;
            }
            Recording.AndroidMediaCodecEncoderQuery.Install();
            AndroidDocumentFileSystem.Register();
            AndroidStorageAccess.Initialize();
            MajDebug.LogInfo(nameof(AndroidRuntime), "Java VM available for MediaCodec and document access.");
        }

        /// <summary>Enables subsequent activity callbacks and delivers the initial launch intent once.</summary>
        internal static unsafe void StartListening()
        {
            Listen(&Receive);
            AndroidJNI.InvokeAttached(() =>
            {
                using var activity = CurrentActivity;
                using var intent = activity.GetIntent();
                OnNewIntent?.Invoke(null, intent);
            });
        }

        /// <summary>Detaches the application callbacks and cancels any outstanding picker.</summary>
        internal static unsafe void Shutdown()
        {
            Listen(null);
            AndroidStorageAccess.Shutdown();
            OnNewIntent = null;
            OnActivityResult = null;
        }

        /// <summary>Retains a callback's local reference until the main thread has dispatched the intent.</summary>
        /// <param name="request">A negative value denotes a new intent. Otherwise this is the original request code.</param>
        /// <param name="result">The activity result code.</param>
        /// <param name="value">A borrowed local Java reference, possibly null on cancellation.</param>
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static void Receive(int request, int result, nint value)
        {
            AndroidJavaObject? reference = null;
            try
            {
                if (value != 0)
                {
                    AndroidJNI.InvokeAttached(() => reference = new AndroidJavaObject(value));
                }
                PlayerSession.MainThread.Post(_ => Dispatch(request, result, reference), null);
            }
            catch (Exception error)
            {
                // Exceptions must not propagate through the Java callback.
                reference?.Dispose();
                MajDebug.LogException(error);
            }
        }

        /// <summary>Re-enters the original managed callbacks on Godot's main thread.</summary>
        /// <param name="request">An activity request code or the new intent marker.</param>
        /// <param name="result">The activity result code.</param>
        /// <param name="reference">The retained intent reference released after the callback.</param>
        private static void Dispatch(int request, int result, AndroidJavaObject? reference)
        {
            using var retained = reference;
            try
            {
                AndroidJNI.InvokeAttached(() =>
                {
                    using var intent = retained.ToWrapper<Intent>(ownsReference: false);
                    if (request < 0)
                    {
                        OnNewIntent?.Invoke(null, intent);
                    }
                    else
                    {
                        OnActivityResult?.Invoke(null, request, result, intent);
                    }
                });
            }
            catch (Exception error)
            {
                MajDebug.LogException(error);
            }
        }

        /// <summary>Marshals the original picker launch to Android's UI thread through Godot's runtime plugin.</summary>
        /// <param name="action">The launch operation with its original request and cancellation state.</param>
        /// <exception cref="InvalidOperationException">The application or its Android dispatcher is unavailable.</exception>
        internal static void RunOnUiThread(Action action)
        {
            var plugin = Engine.GetSingleton("AndroidRuntime")
                ?? throw new InvalidOperationException("The Android runtime plugin is unavailable.");
            var activity = plugin.Call("getActivity").AsGodotObject()
                ?? throw new InvalidOperationException("No Android activity is available.");
            var runnable = plugin.Call("createRunnableFromGodotCallable", Callable.From(action)).AsGodotObject()
                ?? throw new InvalidOperationException("The Android runtime could not schedule the activity.");
            activity.Call("runOnUiThread", runnable);
            if (JavaClassWrapper.GetException() != null)
            {
                throw new InvalidOperationException("Android failed to dispatch the picker request.");
            }
        }
    }
}
#endif
