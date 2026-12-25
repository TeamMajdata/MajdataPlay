// SPDX-License-Identifier: GPL-3.0-only
// Keep the VM handle provided by Android, never an environment tied to a Java thread.
#include <jni.h>
#include <stdatomic.h>
#include <stddef.h>
#include <stdint.h>

static _Atomic(JavaVM *) runtime;
static jobject application_loader;
static jmethodID load_class;
typedef void (*activity_callback)(jint, jint, jobject);
static _Atomic(activity_callback) listener;

// A fixed-size SurfaceView has two distinct pixel sizes. Publish layout
// changes as one atomic pair, without crossing into Java from each frame.
static _Atomic(uint64_t) layout_size;

JNIEXPORT void JNICALL Java_net_majdata_majdataplay_GodotActivityEvents_publishLayout(
    JNIEnv *env, jclass type, jint width, jint height)
{
    (void)env;
    (void)type;
    uint64_t size = width > 0 && height > 0 ? ((uint64_t)(uint32_t)width << 32) | (uint32_t)height : 0;
    atomic_store(&layout_size, size);
}

JNIEXPORT uint64_t majdata_android_layout_size(void)
{
    return atomic_load(&layout_size);
}

// Godot's touch events carry no contact size. The UI thread publishes it per
// pointer before the event is queued, and the player samples it on demand.
static _Atomic(float) contact_radius[32];

JNIEXPORT void JNICALL Java_net_majdata_majdataplay_GodotActivityEvents_publishRadius(
    JNIEnv *env, jclass type, jint pointer, jfloat radius)
{
    (void)env;
    (void)type;
    if (pointer >= 0 && pointer < 32)
    {
        atomic_store(&contact_radius[pointer], radius);
    }
}

JNIEXPORT float majdata_android_touch_radius(int32_t pointer)
{
    return pointer >= 0 && pointer < 32 ? atomic_load(&contact_radius[pointer]) : 0;
}

JNIEXPORT void majdata_android_listen(activity_callback callback)
{
    atomic_store(&listener, callback);
}

JNIEXPORT void JNICALL Java_net_majdata_majdataplay_GodotActivityEvents_deliver(
    JNIEnv *env, jclass type, jint request, jint result, jobject intent)
{
    (void)env;
    (void)type;
    activity_callback callback = atomic_load(&listener);
    if (callback)
    {
        callback(request, result, intent);
    }
}

// A thread attached by a .NET storage worker does not inherit the APK class
// loader. Use the loader captured on the initiating Java thread for app types.
JNIEXPORT jclass majdata_android_class(JNIEnv *env, jstring name)
{
    if (!application_loader)
    {
        return NULL;
    }
    return (jclass)(*env)->CallObjectMethod(env, application_loader, load_class, name);
}

JNIEXPORT jint JNICALL JNI_OnLoad(JavaVM *vm, void *reserved)
{
    (void)reserved;
    JNIEnv *env = NULL;
    if ((*vm)->GetEnv(vm, (void **)&env, JNI_VERSION_1_6) != JNI_OK)
    {
        return JNI_ERR;
    }
    jclass activity = (*env)->FindClass(env, "net/majdata/majdataplay/GodotActivityEvents");
    jclass type = activity ? (*env)->GetObjectClass(env, activity) : NULL;
    jmethodID getter = type ? (*env)->GetMethodID(env, type, "getClassLoader", "()Ljava/lang/ClassLoader;") : NULL;
    jobject loader = getter ? (*env)->CallObjectMethod(env, activity, getter) : NULL;
    if ((*env)->ExceptionCheck(env) || !loader)
    {
        return JNI_ERR;
    }
    jclass loader_type = (*env)->GetObjectClass(env, loader);
    load_class = loader_type ? (*env)->GetMethodID(env, loader_type, "loadClass", "(Ljava/lang/String;)Ljava/lang/Class;") : NULL;
    if (!load_class)
    {
        return JNI_ERR;
    }
    application_loader = (*env)->NewGlobalRef(env, loader);
    if (!application_loader)
    {
        return JNI_ERR;
    }
    atomic_store(&runtime, vm);
    return JNI_VERSION_1_6;
}

JNIEXPORT void JNICALL JNI_OnUnload(JavaVM *vm, void *reserved)
{
    (void)reserved;
    atomic_store(&listener, NULL);
    atomic_store(&runtime, NULL);
    JNIEnv *env = NULL;
    if ((*vm)->GetEnv(vm, (void **)&env, JNI_VERSION_1_6) == JNI_OK && application_loader)
    {
        (*env)->DeleteGlobalRef(env, application_loader);
        application_loader = NULL;
    }
}

// The process owns the returned VM. MajFFmpeg performs its own registration.
JNIEXPORT JavaVM *majdata_android_java_vm(void)
{
    return atomic_load(&runtime);
}

// JNI 1.6 uses the same slot numbers on ARMv7 and ARM64. The managed
// dispatcher indexes by native pointers and passes the union by address.
_Static_assert(sizeof(jvalue) == 8, "JNI arguments must occupy eight bytes");
_Static_assert(sizeof(jchar) == 2 && sizeof(jboolean) == 1, "Invalid JNI primitives");
_Static_assert(offsetof(struct JNINativeInterface, FindClass) == 6 * sizeof(void *), "JNI class lookup offset");
_Static_assert(offsetof(struct JNINativeInterface, CallIntMethodA) == 51 * sizeof(void *), "JNI invocation offset");
_Static_assert(offsetof(struct JNINativeInterface, GetIntArrayRegion) == 203 * sizeof(void *), "JNI array offset");
_Static_assert(offsetof(struct JNINativeInterface, SetIntField) == 109 * sizeof(void *), "JNI int field offset");
_Static_assert(offsetof(struct JNINativeInterface, SetFloatField) == 111 * sizeof(void *), "JNI float field offset");

// Attach only native worker threads. Godot and the Android runtime own
// their own attachments and must retain them after the call returns.
JNIEXPORT JNIEnv *majdata_android_attach(int *owned)
{
    JavaVM *vm = atomic_load(&runtime);
    JNIEnv *env = NULL;
    *owned = 0;
    if (!vm)
    {
        return NULL;
    }
    jint status = (*vm)->GetEnv(vm, (void **)&env, JNI_VERSION_1_6);
    if (status == JNI_EDETACHED)
    {
        status = (*vm)->AttachCurrentThread(vm, &env, NULL);
        *owned = status == JNI_OK;
    }
    return status == JNI_OK ? env : NULL;
}

JNIEXPORT jint majdata_android_detach(void)
{
    JavaVM *vm = atomic_load(&runtime);
    return vm ? (*vm)->DetachCurrentThread(vm) : JNI_ERR;
}
