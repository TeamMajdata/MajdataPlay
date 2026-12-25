#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace UnityEngine
{
    /// <summary>Adapts the JNI entry points used by the existing generated Android runtime assembly.</summary>
    /// <remarks>
    /// Function indices follow the stable JNI 1.6 native interface in the Android NDK's jni.h.
    /// Every address is pointer-sized. Calls use the A variants with a pinned eight-byte jvalue union,
    /// avoiding variadic calling conventions on ARMv7. Java exceptions are handled by the original bindings.
    /// </remarks>
    public static unsafe class AndroidJNI
    {
        /// <summary>The current thread's environment during a scoped call.</summary>
        [ThreadStatic]
        private static nint s_env;

        /// <summary>Gets the VM supplied to the Android host at JNI_OnLoad.</summary>
        /// <returns>A borrowed JavaVM pointer.</returns>
        [DllImport("majdata_android", CallingConvention = CallingConvention.Cdecl, EntryPoint = "majdata_android_java_vm")]
        public static extern nint GetJavaVM();

        /// <summary>Acquires this thread's environment, attaching an unmanaged worker only if needed.</summary>
        /// <param name="owned">Nonzero if the caller owns a new VM attachment.</param>
        /// <returns>The thread-local JNI environment or zero when unavailable.</returns>
        [DllImport("majdata_android", CallingConvention = CallingConvention.Cdecl, EntryPoint = "majdata_android_attach")]
        private static extern nint Attach(out int owned);

        /// <summary>Releases a worker attachment made by the adapter.</summary>
        /// <returns>The VM status code.</returns>
        [DllImport("majdata_android", CallingConvention = CallingConvention.Cdecl, EntryPoint = "majdata_android_detach")]
        private static extern int Detach();

        /// <summary>Runs an original Java binding call inside the current thread's attachment scope.</summary>
        /// <param name="action">Synchronous JNI operation, including disposal of any retained references.</param>
        /// <exception cref="InvalidOperationException">The Android runtime could not attach the worker.</exception>
        public static void InvokeAttached(Action action)
        {
            if (s_env != 0)
            {
                action();
                return;
            }
            s_env = Attach(out var owned);
            if (s_env == 0)
            {
                throw new InvalidOperationException("Cannot attach this worker to the Android runtime.");
            }
            try
            {
                action();
            }
            finally
            {
                s_env = 0;
                if (owned != 0)
                {
                    Detach();
                }
            }
        }

        /// <summary>Resolves a native entry on the current thread, never caching a JNIEnv across threads.</summary>
        /// <param name="slot">Function index from the Android NDK interface table.</param>
        /// <returns>The native function pointer at the selected index.</returns>
        /// <exception cref="InvalidOperationException">The caller is outside an attachment scope.</exception>
        private static nint Entry(int slot)
        {
            if (s_env == 0)
            {
                throw new InvalidOperationException("JNI access requires an attached thread.");
            }
            return (*(nint**)s_env)[slot];
        }

        /// <summary>Resolves project Java types with the application class loader on native workers.</summary>
        /// <param name="environment">JNI environment of the calling thread.</param>
        /// <param name="name">Local Java string containing the dotted binary name.</param>
        /// <returns>A local class reference. Java owns any pending exception.</returns>
        [DllImport("majdata_android", CallingConvention = CallingConvention.Cdecl, EntryPoint = "majdata_android_class")]
        private static extern nint LoadApplicationClass(nint environment, nint name);

        /// <summary>Finds a Java class by its binary name.</summary>
        /// <param name="name">Slash-separated class name supplied by the binding generator.</param>
        /// <returns>A local class reference.</returns>
        public static nint FindClass(string name)
        {
            if (name.StartsWith("net/majdata/", StringComparison.Ordinal))
            {
                var binaryName = NewString(name.Replace('/', '.'));
                if (binaryName == 0)
                {
                    return 0;
                }
                try
                {
                    return LoadApplicationClass(s_env, binaryName);
                }
                finally
                {
                    DeleteLocalRef(binaryName);
                }
            }
            fixed (byte* text = Encoding.UTF8.GetBytes(name + "\0"))
            {
                return ((delegate* unmanaged[Cdecl]<nint, byte*, nint>)Entry(6))(s_env, text);
            }
        }

        /// <summary>Copies managed UTF-16 data without using modified UTF-8 for user strings.</summary>
        /// <param name="value">Text passed by the binding.</param>
        /// <returns>A local Java string reference.</returns>
        public static nint NewString(string value)
        {
            fixed (char* text = value)
            {
                return ((delegate* unmanaged[Cdecl]<nint, char*, int, nint>)Entry(163))(s_env, text, value.Length);
            }
        }

        /// <summary>Copies the Java string's UTF-16 contents and releases its native pin.</summary>
        /// <param name="value">Java string reference.</param>
        /// <returns>The managed string, or null if the VM raised an exception.</returns>
        public static string? GetStringChars(nint value)
        {
            var length = ((delegate* unmanaged[Cdecl]<nint, nint, int>)Entry(164))(s_env, value);
            var text = ((delegate* unmanaged[Cdecl]<nint, nint, byte*, char*>)Entry(165))(s_env, value, null);
            if (text == null)
            {
                return null;
            }
            try
            {
                return new string(text, 0, length);
            }
            finally
            {
                ((delegate* unmanaged[Cdecl]<nint, nint, char*, void>)Entry(166))(s_env, value, text);
            }
        }

        /// <summary>Looks up a generated field or method descriptor.</summary>
        /// <param name="entry">JNI lookup function.</param>
        /// <param name="owner">Declaring Java class.</param>
        /// <param name="name">Generated member name.</param>
        /// <param name="descriptor">JNI signature of the requested member.</param>
        /// <returns>The requested identifier, or zero on a Java exception.</returns>
        private static nint Lookup(int entry, nint owner, string name, string descriptor)
        {
            fixed (byte* key = Encoding.UTF8.GetBytes(name + "\0"))
            fixed (byte* signature = Encoding.UTF8.GetBytes(descriptor + "\0"))
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, byte*, byte*, nint>)Entry(entry))(s_env, owner, key, signature);
            }
        }

        /// <summary>Copies a managed primitive array into a newly allocated Java array.</summary>
        /// <typeparam name="T">Primitive with the native array element width.</typeparam>
        /// <param name="values">Source array.</param>
        /// <param name="create">JNI NewArray slot for this primitive.</param>
        /// <param name="write">JNI SetArrayRegion slot for this primitive.</param>
        /// <returns>The local Java array reference.</returns>
        private static nint ToArray<T>(T[] values, int create, int write) where T : unmanaged
        {
            var array = ((delegate* unmanaged[Cdecl]<nint, int, nint>)Entry(create))(s_env, values.Length);
            if (array != 0 && values.Length > 0)
            {
                fixed (T* data = values)
                {
                    ((delegate* unmanaged[Cdecl]<nint, nint, int, int, void*, void>)Entry(write))(s_env, array, 0, values.Length, data);
                }
            }
            return array;
        }

        /// <summary>Copies a Java primitive array directly into its managed counterpart.</summary>
        /// <typeparam name="T">Primitive with the native array element width.</typeparam>
        /// <param name="array">Source Java array.</param>
        /// <param name="read">JNI GetArrayRegion slot for this primitive.</param>
        /// <returns>The owned managed copy.</returns>
        private static T[] FromArray<T>(nint array, int read) where T : unmanaged
        {
            var data = new T[GetArrayLength(array)];
            if (data.Length > 0)
            {
                fixed (T* target = data)
                {
                    ((delegate* unmanaged[Cdecl]<nint, nint, int, int, void*, void>)Entry(read))(s_env, array, 0, data.Length, target);
                }
            }
            return data;
        }

        /// <summary>Forwards the generated binding to JNI ExceptionClear.</summary>
        public static void ExceptionClear()
        {
            ((delegate* unmanaged[Cdecl]<nint, void>)Entry(17))(s_env);
        }

        /// <summary>Forwards the generated binding to JNI ExceptionOccurred.</summary>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint ExceptionOccurred()
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint>)Entry(15))(s_env);
        }

        /// <summary>Forwards the generated binding to JNI GetObjectClass.</summary>
        /// <param name="reference">JNI object reference.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint GetObjectClass(nint reference)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint>)Entry(31))(s_env, reference);
        }

        /// <summary>Forwards the generated binding to JNI NewGlobalRef.</summary>
        /// <param name="reference">JNI object reference.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint NewGlobalRef(nint reference)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint>)Entry(21))(s_env, reference);
        }

        /// <summary>Forwards the generated binding to JNI NewLocalRef.</summary>
        /// <param name="reference">JNI object reference.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint NewLocalRef(nint reference)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint>)Entry(25))(s_env, reference);
        }

        /// <summary>Forwards the generated binding to JNI PopLocalFrame.</summary>
        /// <param name="reference">JNI object reference.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint PopLocalFrame(nint reference)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint>)Entry(20))(s_env, reference);
        }

        /// <summary>Forwards the generated binding to JNI DeleteGlobalRef.</summary>
        /// <param name="reference">JNI object reference.</param>
        public static void DeleteGlobalRef(nint reference)
        {
            ((delegate* unmanaged[Cdecl]<nint, nint, void>)Entry(22))(s_env, reference);
        }

        /// <summary>Forwards the generated binding to JNI DeleteLocalRef.</summary>
        /// <param name="reference">JNI object reference.</param>
        public static void DeleteLocalRef(nint reference)
        {
            ((delegate* unmanaged[Cdecl]<nint, nint, void>)Entry(23))(s_env, reference);
        }

        /// <summary>Forwards the generated binding to JNI IsInstanceOf.</summary>
        /// <param name="reference">JNI object reference.</param>
        /// <param name="owner">Declaring Java class or instance.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static bool IsInstanceOf(nint reference, nint owner)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, byte>)Entry(32))(s_env, reference, owner) != 0;
        }

        /// <summary>Forwards the generated binding to JNI PushLocalFrame.</summary>
        /// <param name="capacity">Requested local reference capacity.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static int PushLocalFrame(int capacity)
        {
            return ((delegate* unmanaged[Cdecl]<nint, int, int>)Entry(19))(s_env, capacity);
        }

        /// <summary>Forwards the generated binding to JNI GetArrayLength.</summary>
        /// <param name="array">Java array reference.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static int GetArrayLength(nint array)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, int>)Entry(171))(s_env, array);
        }

        /// <summary>Forwards the generated binding to JNI NewObjectArray.</summary>
        /// <param name="length">Element count.</param>
        /// <param name="owner">Declaring Java class or instance.</param>
        /// <param name="value">Object stored in the array.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint NewObjectArray(int length, nint owner, nint value)
        {
            return ((delegate* unmanaged[Cdecl]<nint, int, nint, nint, nint>)Entry(172))(s_env, length, owner, value);
        }

        /// <summary>Forwards the generated binding to JNI GetObjectArrayElement.</summary>
        /// <param name="array">Java array reference.</param>
        /// <param name="index">Zero-based element position.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint GetObjectArrayElement(nint array, int index)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, int, nint>)Entry(173))(s_env, array, index);
        }

        /// <summary>Forwards the generated binding to JNI SetObjectArrayElement.</summary>
        /// <param name="array">Java array reference.</param>
        /// <param name="index">Zero-based element position.</param>
        /// <param name="value">Object stored in the array.</param>
        public static void SetObjectArrayElement(nint array, int index, nint value)
        {
            ((delegate* unmanaged[Cdecl]<nint, nint, int, nint, void>)Entry(174))(s_env, array, index, value);
        }

        /// <summary>Forwards the generated binding to JNI GetMethodID.</summary>
        /// <param name="owner">Declaring Java class or instance.</param>
        /// <param name="name">Generated member name.</param>
        /// <param name="descriptor">JNI type or method descriptor.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint GetMethodID(nint owner, string name, string descriptor)
        {
            return Lookup(33, owner, name, descriptor);
        }

        /// <summary>Forwards the generated binding to JNI GetStaticMethodID.</summary>
        /// <param name="owner">Declaring Java class or instance.</param>
        /// <param name="name">Generated member name.</param>
        /// <param name="descriptor">JNI type or method descriptor.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint GetStaticMethodID(nint owner, string name, string descriptor)
        {
            return Lookup(113, owner, name, descriptor);
        }

        /// <summary>Forwards the generated binding to JNI GetFieldID.</summary>
        /// <param name="owner">Declaring Java class or instance.</param>
        /// <param name="name">Generated member name.</param>
        /// <param name="descriptor">JNI type or method descriptor.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint GetFieldID(nint owner, string name, string descriptor)
        {
            return Lookup(94, owner, name, descriptor);
        }

        /// <summary>Forwards the generated binding to JNI GetStaticFieldID.</summary>
        /// <param name="owner">Declaring Java class or instance.</param>
        /// <param name="name">Generated member name.</param>
        /// <param name="descriptor">JNI type or method descriptor.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint GetStaticFieldID(nint owner, string name, string descriptor)
        {
            return Lookup(144, owner, name, descriptor);
        }

        /// <summary>Forwards the generated binding to JNI NewObjectA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint NewObject(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, nint>)Entry(30))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI CallObjectMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint CallObjectMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, nint>)Entry(36))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetObjectField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint GetObjectField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint>)Entry(95))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI CallStaticObjectMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint CallStaticObjectMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, nint>)Entry(116))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetStaticObjectField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint GetStaticObjectField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, nint>)Entry(145))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI CallVoidMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        public static void CallVoidMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, void>)Entry(63))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI CallStaticVoidMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        public static void CallStaticVoidMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, void>)Entry(143))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI CallBooleanMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static bool CallBooleanMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, byte>)Entry(39))(s_env, target, member, data) != 0;
            }
        }

        /// <summary>Forwards the generated binding to JNI GetBooleanField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static bool GetBooleanField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, byte>)Entry(96))(s_env, target, member) != 0;
        }

        /// <summary>Forwards the generated binding to JNI CallStaticBooleanMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static bool CallStaticBooleanMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, byte>)Entry(119))(s_env, target, member, data) != 0;
            }
        }

        /// <summary>Forwards the generated binding to JNI GetStaticBooleanField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static bool GetStaticBooleanField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, byte>)Entry(146))(s_env, target, member) != 0;
        }

        /// <summary>Forwards the generated binding to JNI NewBooleanArray.</summary>
        /// <param name="values">Managed array to copy.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint ToBooleanArray(bool[] values)
        {
            return ToArray(values, 175, 207);
        }

        /// <summary>Forwards the generated binding to JNI GetBooleanArrayRegion.</summary>
        /// <param name="array">Java array reference.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static bool[] FromBooleanArray(nint array)
        {
            return FromArray<bool>(array, 199);
        }

        /// <summary>Forwards the generated binding to JNI CallByteMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static sbyte CallSByteMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, sbyte>)Entry(42))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetByteField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static sbyte GetSByteField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, sbyte>)Entry(97))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI CallStaticByteMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static sbyte CallStaticSByteMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, sbyte>)Entry(122))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetStaticByteField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static sbyte GetStaticSByteField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, sbyte>)Entry(147))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI NewByteArray.</summary>
        /// <param name="values">Managed array to copy.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint ToSByteArray(sbyte[] values)
        {
            return ToArray(values, 176, 208);
        }

        /// <summary>Forwards the generated binding to JNI GetByteArrayRegion.</summary>
        /// <param name="array">Java array reference.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static sbyte[] FromSByteArray(nint array)
        {
            return FromArray<sbyte>(array, 200);
        }

        /// <summary>Forwards the generated binding to JNI CallCharMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static char CallCharMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return (char)((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, ushort>)Entry(45))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetCharField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static char GetCharField(nint target, nint member)
        {
            return (char)((delegate* unmanaged[Cdecl]<nint, nint, nint, ushort>)Entry(98))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI CallStaticCharMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static char CallStaticCharMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return (char)((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, ushort>)Entry(125))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetStaticCharField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static char GetStaticCharField(nint target, nint member)
        {
            return (char)((delegate* unmanaged[Cdecl]<nint, nint, nint, ushort>)Entry(148))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI NewCharArray.</summary>
        /// <param name="values">Managed array to copy.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint ToCharArray(char[] values)
        {
            return ToArray(values, 177, 209);
        }

        /// <summary>Forwards the generated binding to JNI GetCharArrayRegion.</summary>
        /// <param name="array">Java array reference.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static char[] FromCharArray(nint array)
        {
            return FromArray<char>(array, 201);
        }

        /// <summary>Forwards the generated binding to JNI CallShortMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static short CallShortMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, short>)Entry(48))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetShortField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static short GetShortField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, short>)Entry(99))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI CallStaticShortMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static short CallStaticShortMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, short>)Entry(128))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetStaticShortField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static short GetStaticShortField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, short>)Entry(149))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI NewShortArray.</summary>
        /// <param name="values">Managed array to copy.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint ToShortArray(short[] values)
        {
            return ToArray(values, 178, 210);
        }

        /// <summary>Forwards the generated binding to JNI GetShortArrayRegion.</summary>
        /// <param name="array">Java array reference.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static short[] FromShortArray(nint array)
        {
            return FromArray<short>(array, 202);
        }

        /// <summary>Forwards the generated binding to JNI CallIntMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static int CallIntMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, int>)Entry(51))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards a numeric field assignment to JNI SetIntField.</summary>
        /// <param name="target">Receiver retained by the generated wrapper.</param>
        /// <param name="member">Resolved instance field identifier.</param>
        /// <param name="value">Value to write.</param>
        internal static void SetIntField(nint target, nint member, int value)
        {
            ((delegate* unmanaged[Cdecl]<nint, nint, nint, int, void>)Entry(109))(s_env, target, member, value);
        }

        /// <summary>Forwards the generated binding to JNI GetIntField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static int GetIntField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, int>)Entry(100))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI CallStaticIntMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static int CallStaticIntMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, int>)Entry(131))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetStaticIntField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static int GetStaticIntField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, int>)Entry(150))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI NewIntArray.</summary>
        /// <param name="values">Managed array to copy.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint ToIntArray(int[] values)
        {
            return ToArray(values, 179, 211);
        }

        /// <summary>Forwards the generated binding to JNI GetIntArrayRegion.</summary>
        /// <param name="array">Java array reference.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static int[] FromIntArray(nint array)
        {
            return FromArray<int>(array, 203);
        }

        /// <summary>Forwards the generated binding to JNI CallLongMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static long CallLongMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, long>)Entry(54))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetLongField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static long GetLongField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, long>)Entry(101))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI CallStaticLongMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static long CallStaticLongMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, long>)Entry(134))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetStaticLongField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static long GetStaticLongField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, long>)Entry(151))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI NewLongArray.</summary>
        /// <param name="values">Managed array to copy.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint ToLongArray(long[] values)
        {
            return ToArray(values, 180, 212);
        }

        /// <summary>Forwards the generated binding to JNI GetLongArrayRegion.</summary>
        /// <param name="array">Java array reference.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static long[] FromLongArray(nint array)
        {
            return FromArray<long>(array, 204);
        }

        /// <summary>Forwards the generated binding to JNI CallFloatMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static float CallFloatMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, float>)Entry(57))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards a numeric field assignment to JNI SetFloatField.</summary>
        /// <param name="target">Receiver retained by the generated wrapper.</param>
        /// <param name="member">Resolved instance field identifier.</param>
        /// <param name="value">Value to write.</param>
        internal static void SetFloatField(nint target, nint member, float value)
        {
            ((delegate* unmanaged[Cdecl]<nint, nint, nint, float, void>)Entry(111))(s_env, target, member, value);
        }

        /// <summary>Forwards the generated binding to JNI GetFloatField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static float GetFloatField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, float>)Entry(102))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI CallStaticFloatMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static float CallStaticFloatMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, float>)Entry(137))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetStaticFloatField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static float GetStaticFloatField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, float>)Entry(152))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI NewFloatArray.</summary>
        /// <param name="values">Managed array to copy.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint ToFloatArray(float[] values)
        {
            return ToArray(values, 181, 213);
        }

        /// <summary>Forwards the generated binding to JNI GetFloatArrayRegion.</summary>
        /// <param name="array">Java array reference.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static float[] FromFloatArray(nint array)
        {
            return FromArray<float>(array, 205);
        }

        /// <summary>Forwards the generated binding to JNI CallDoubleMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static double CallDoubleMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, double>)Entry(60))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetDoubleField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static double GetDoubleField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, double>)Entry(103))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI CallStaticDoubleMethodA.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <param name="arguments">Arguments in JNI union layout.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static double CallStaticDoubleMethod(nint target, nint member, jvalue[] arguments)
        {
            fixed (jvalue* data = arguments)
            {
                return ((delegate* unmanaged[Cdecl]<nint, nint, nint, jvalue*, double>)Entry(140))(s_env, target, member, data);
            }
        }

        /// <summary>Forwards the generated binding to JNI GetStaticDoubleField.</summary>
        /// <param name="target">Receiver object or declaring class.</param>
        /// <param name="member">Field or method identifier.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static double GetStaticDoubleField(nint target, nint member)
        {
            return ((delegate* unmanaged[Cdecl]<nint, nint, nint, double>)Entry(153))(s_env, target, member);
        }

        /// <summary>Forwards the generated binding to JNI NewDoubleArray.</summary>
        /// <param name="values">Managed array to copy.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static nint ToDoubleArray(double[] values)
        {
            return ToArray(values, 182, 214);
        }

        /// <summary>Forwards the generated binding to JNI GetDoubleArrayRegion.</summary>
        /// <param name="array">Java array reference.</param>
        /// <returns>The value returned by the Java runtime.</returns>
        public static double[] FromDoubleArray(nint array)
        {
            return FromArray<double>(array, 206);
        }
    }
}
