#if UNITY_OPENHARMONY || UNITY_EDITOR
using MajdataPlay.IO.OpenHarmony;
#endif
using System;

#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Makes the samples that are started, moved or paused inside a scope change at the same output frame.</summary>
    /// <remarks>
    /// Only the OpenHarmony engine supports this; on every other backend the scope does nothing. End the scope on the thread that
    /// began it, exactly once, and never keep it across an await, because it holds back the commands of its thread.
    /// </remarks>
    internal readonly struct AudioGroupScope : IDisposable
    {
#if UNITY_OPENHARMONY || UNITY_EDITOR
        /// <summary>The engine that collects the commands, or null when it opened no group.</summary>
        private readonly OHAudioEngine? _engine;

        /// <summary>Begins to collect the commands of the calling thread.</summary>
        /// <param name="engine">The engine that plays the samples.</param>
        /// <exception cref="ObjectDisposedException">The engine has been released.</exception>
        internal AudioGroupScope(OHAudioEngine engine)
        {
            _engine = engine.TryBeginGroup() ? engine : null;
        }

#endif
        /// <summary>Submits the collected commands.</summary>
        public void Dispose()
        {
#if UNITY_OPENHARMONY || UNITY_EDITOR
            _engine?.EndGroup();
#endif
        }
    }
}
