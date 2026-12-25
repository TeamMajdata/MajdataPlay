#nullable enable
using System;
using System.Threading;

namespace UnityEngine
{
    /// <summary>Owns one global JNI reference on behalf of the repository's JavaObjectReference class.</summary>
    public sealed class AndroidJavaObject : IDisposable
    {
        /// <summary>Owned global reference, cleared once on disposal.</summary>
        private nint _reference;

        /// <summary>Retains the local reference beyond its current JNI frame.</summary>
        /// <param name="value">Live local or global Java reference.</param>
        /// <exception cref="ArgumentException">No Java reference was provided.</exception>
        /// <exception cref="InvalidOperationException">JNI could not retain the object.</exception>
        public AndroidJavaObject(nint value)
        {
            if (value == 0)
            {
                throw new ArgumentException("A Java reference is required.", nameof(value));
            }
            _reference = AndroidJNI.NewGlobalRef(value);
            if (_reference == 0)
            {
                throw new InvalidOperationException("Could not retain a Java object.");
            }
        }

        /// <summary>Exposes a borrowed reference for one generated binding call.</summary>
        /// <returns>The current global JNI reference, or zero after disposal.</returns>
        public nint GetRawObject()
        {
            return Volatile.Read(ref _reference);
        }

        /// <summary>Assigns an integer field used by the original display mode selector.</summary>
        /// <param name="name">The Java instance field name.</param>
        /// <param name="value">The 32-bit integer value.</param>
        /// <exception cref="InvalidOperationException">The field is unavailable or Java rejected the assignment.</exception>
        public void Set(string name, int value)
        {
            WriteField(name, "I", (target, field) => AndroidJNI.SetIntField(target, field, value));
        }

        /// <summary>Assigns a floating-point field used by the original refresh rate selector.</summary>
        /// <param name="name">The Java instance field name.</param>
        /// <param name="value">The 32-bit floating-point value.</param>
        /// <exception cref="InvalidOperationException">The field is unavailable or Java rejected the assignment.</exception>
        public void Set(string name, float value)
        {
            WriteField(name, "F", (target, field) => AndroidJNI.SetFloatField(target, field, value));
        }

        /// <summary>Scopes the JNI receiver class and any pending exception to one original field assignment.</summary>
        /// <param name="name">The Java field name.</param>
        /// <param name="signature">The JNI field descriptor.</param>
        /// <param name="write">The matching typed setter.</param>
        /// <exception cref="InvalidOperationException">The object or field could not be used.</exception>
        private void WriteField(string name, string signature, Action<nint, nint> write)
        {
            AndroidJNI.InvokeAttached(() =>
            {
                var target = GetRawObject();
                if (target == 0)
                {
                    throw new InvalidOperationException("The Java receiver was released.");
                }
                var type = AndroidJNI.GetObjectClass(target);
                try
                {
                    var field = type == 0 ? 0 : AndroidJNI.GetFieldID(type, name, signature);
                    if (field != 0)
                    {
                        write(target, field);
                    }
                    var error = AndroidJNI.ExceptionOccurred();
                    if (error != 0)
                    {
                        AndroidJNI.ExceptionClear();
                        AndroidJNI.DeleteLocalRef(error);
                        throw new InvalidOperationException($"Could not set Java field {name}.");
                    }
                    if (field == 0)
                    {
                        throw new InvalidOperationException($"Missing Java field {name}.");
                    }
                }
                finally
                {
                    if (type != 0)
                    {
                        AndroidJNI.DeleteLocalRef(type);
                    }
                }
            });
        }

        /// <summary>Releases the owned reference without changing any existing VM attachment.</summary>
        public void Dispose()
        {
            var reference = Interlocked.Exchange(ref _reference, 0);
            if (reference != 0)
            {
                AndroidJNI.InvokeAttached(() => AndroidJNI.DeleteGlobalRef(reference));
            }
        }
    }
}
