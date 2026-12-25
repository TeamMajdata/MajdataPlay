#nullable enable
using System.Runtime.Intrinsics;

namespace Unity.Mathematics
{
    /// <summary>Adapts the integer operations of MajFFmpeg's source kernels to Vector128.</summary>
    internal readonly struct int4
    {
        /// <summary>Four channels in the original lane order.</summary>
        private readonly Vector128<int> _lanes;

        /// <summary>Gets the first channel.</summary>
        public int x => _lanes[0];

        /// <summary>Gets the second channel.</summary>
        public int y => _lanes[1];

        /// <summary>Gets the third channel.</summary>
        public int z => _lanes[2];

        /// <summary>Gets the fourth channel.</summary>
        public int w => _lanes[3];

        /// <summary>Reads one of the four channels by index.</summary>
        /// <param name="index">Zero-based channel.</param>
        public int this[int index] => _lanes[index];

        /// <summary>Gets the even lanes.</summary>
        public Vector64<int> xz => Vector64.Create(x, z);

        /// <summary>Gets the odd lanes.</summary>
        public Vector64<int> yw => Vector64.Create(y, w);

        /// <summary>Wraps a signed vector.</summary>
        /// <param name="lanes">The four channels.</param>
        private int4(Vector128<int> lanes)
        {
            _lanes = lanes;
        }

        /// <summary>Joins the two input pairs.</summary>
        /// <param name="a">Low channels.</param>
        /// <param name="b">High channels.</param>
        public int4(Vector64<int> a, Vector64<int> b) : this(Vector128.Create(a, b))
        {
        }

        /// <summary>Interprets channel words as signed integers.</summary>
        /// <param name="v">The channel words.</param>
        /// <returns>Signed lanes.</returns>
        public static explicit operator int4(uint4 v)
        {
            return new int4(v.Bits.AsInt32());
        }

        /// <summary>Adds channel vectors.</summary>
        /// <param name="a">Left input.</param>
        /// <param name="b">Right input.</param>
        /// <returns>The component sums.</returns>
        public static int4 operator +(int4 a, int4 b)
        {
            return new int4(a._lanes + b._lanes);
        }

        /// <summary>Offsets the channels.</summary>
        /// <param name="a">The channels.</param>
        /// <param name="b">The offset.</param>
        /// <returns>The offset channels.</returns>
        public static int4 operator +(int4 a, int b)
        {
            return new int4(a._lanes + Vector128.Create(b));
        }

        /// <summary>Scales each channel.</summary>
        /// <param name="a">The coefficient.</param>
        /// <param name="b">The channels.</param>
        /// <returns>The scaled channels.</returns>
        public static int4 operator *(int a, int4 b)
        {
            return new int4(a * b._lanes);
        }

        /// <summary>Applies the fixed-point shift.</summary>
        /// <param name="a">The channels.</param>
        /// <param name="b">The shift count.</param>
        /// <returns>The shifted channels.</returns>
        public static int4 operator >>(int4 a, int b)
        {
            return new int4(a._lanes >> b);
        }
    }
}
