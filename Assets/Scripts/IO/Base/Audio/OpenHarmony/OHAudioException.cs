#if UNITY_OPENHARMONY || UNITY_EDITOR
using System;

#nullable enable
namespace MajdataPlay.IO.OpenHarmony
{
    /// <summary>Reports a failed operation of the MajAudio library.</summary>
    internal sealed class OHAudioException : Exception
    {
        /// <summary>Creates an exception.</summary>
        /// <param name="message">What failed.</param>
        /// <param name="result">The reason.</param>
        /// <param name="innerException">The managed cause, if any.</param>
        internal OHAudioException(string message, OHAudioResult result, Exception? innerException = null) : base(message, innerException)
        {
            Result = result;
        }

        /// <summary>Gets the reason of the failure.</summary>
        internal OHAudioResult Result { get; }

        /// <summary>Throws when a call failed, after the library's own messages about it have been logged.</summary>
        /// <param name="result">The result of the call.</param>
        /// <param name="operation">What was attempted, as the subject of a sentence.</param>
        /// <exception cref="OHAudioException"><paramref name="result"/> is a failure.</exception>
        internal static void ThrowIfFailed(OHAudioResult result, string operation)
        {
            if (result >= OHAudioResult.Ok)
            {
                return;
            }
            OHAudioLog.Drain();
            throw new OHAudioException($"{operation} failed: {result}", result);
        }
    }
}
#endif
