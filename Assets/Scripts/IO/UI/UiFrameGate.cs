#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Allows a business handler or observer to advance once per timeline frame and reset generation.</summary>
    internal struct UiFrameGate
    {
        /// <summary>Last accepted frame. Its identifiers remain available when its data expires.</summary>
        private UiInputFrame _last;

        /// <summary>Admits a live frame before invoking any potentially reentrant handlers.</summary>
        /// <param name="frame">The publication to check.</param>
        /// <returns>True on the first delivery of a valid frame.</returns>
        internal bool TryEnter(in UiInputFrame frame)
        {
            if (!frame.IsValid || (_last.Frame == frame.Frame && _last.Generation == frame.Generation))
            {
                return false;
            }
            _last = frame;
            return true;
        }
    }
}
