#nullable enable
using System.Runtime.InteropServices;

namespace UnityEngine
{
    /// <summary>The JNI argument union used by the repository's generated Java bindings.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 8)]
    public struct jvalue
    {
        /// <summary>JNI bool argument at the shared union address.</summary>
        [FieldOffset(0)]
        public bool z;

        /// <summary>JNI sbyte argument at the shared union address.</summary>
        [FieldOffset(0)]
        public sbyte b;

        /// <summary>JNI char argument at the shared union address.</summary>
        [FieldOffset(0)]
        public char c;

        /// <summary>JNI short argument at the shared union address.</summary>
        [FieldOffset(0)]
        public short s;

        /// <summary>JNI int argument at the shared union address.</summary>
        [FieldOffset(0)]
        public int i;

        /// <summary>JNI long argument at the shared union address.</summary>
        [FieldOffset(0)]
        public long j;

        /// <summary>JNI float argument at the shared union address.</summary>
        [FieldOffset(0)]
        public float f;

        /// <summary>JNI double argument at the shared union address.</summary>
        [FieldOffset(0)]
        public double d;

        /// <summary>JNI nint argument at the shared union address.</summary>
        [FieldOffset(0)]
        public nint l;
    }
}
