#if UNITY_OPENHARMONY && !UNITY_EDITOR
using System.Runtime.InteropServices;

#nullable enable
namespace MajdataPlay.Rendering.OpenHarmony
{
    /// <summary>Matches <c>OH_NativeVSync_ExpectedRateRange</c>, which needs the minimum, expected and maximum in ascending order.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct NativeVSyncRateRange
    {
        /// <summary>The lowest acceptable rate in hertz.</summary>
        private readonly int _min;
        /// <summary>The highest acceptable rate in hertz.</summary>
        private readonly int _max;
        /// <summary>The preferred rate in hertz.</summary>
        private readonly int _expected;

        /// <summary>Creates a range that accepts a single rate.</summary>
        /// <param name="rate">The rate in hertz.</param>
        public NativeVSyncRateRange(int rate)
        {
            _min = rate;
            _max = rate;
            _expected = rate;
        }
    }
}
#endif
