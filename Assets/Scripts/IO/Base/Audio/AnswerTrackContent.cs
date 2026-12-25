using System;
#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Describes the PCM format of an audio sample.</summary>
    public readonly struct AudioTrackFormat
    {
        /// <summary>Gets the sample rate in hertz.</summary>
        public int SampleRate { get; }

        /// <summary>Gets the channel count.</summary>
        public int Channels { get; }

        /// <summary>Gets a value indicating whether both the sample rate and the channel count are positive.</summary>
        public bool IsValid => SampleRate > 0 && Channels > 0;

        /// <summary>Creates a format.</summary>
        /// <param name="sampleRate">The sample rate in hertz.</param>
        /// <param name="channels">The channel count.</param>
        public AudioTrackFormat(int sampleRate, int channels)
        {
            SampleRate = sampleRate;
            Channels = channels;
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return $"{SampleRate} Hz, {Channels} ch";
        }
    }

    /// <summary>Identifies which answer sound one event plays.</summary>
    public enum AnswerSoundKind
    {
        /// <summary>The ordinary answer sound.</summary>
        Normal = 0,

        /// <summary>The mine answer sound.</summary>
        Mine = 1
    }

    /// <summary>One answer sound onset on the answer track's output timeline.</summary>
    public readonly struct AnswerSoundEvent
    {
        /// <summary>Gets the onset in output seconds.</summary>
        public double Time { get; }

        /// <summary>Gets the answer sound to play.</summary>
        public AnswerSoundKind Kind { get; }

        /// <summary>Creates an event.</summary>
        /// <param name="time">The onset in output seconds.</param>
        /// <param name="kind">The answer sound to play.</param>
        public AnswerSoundEvent(double time, AnswerSoundKind kind)
        {
            Time = time;
            Kind = kind;
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            return $"{Time:F3}s {Kind}";
        }
    }

    /// <summary>Interleaved PCM of one answer sound at the track's sample rate and channel count.</summary>
    public sealed class AnswerSoundPcm
    {
        /// <summary>Gets the interleaved samples.</summary>
        public float[] Samples { get; }

        /// <summary>Gets the sample rate in hertz.</summary>
        public int SampleRate { get; }

        /// <summary>Gets the channel count.</summary>
        public int Channels { get; }

        /// <summary>Gets the frame count.</summary>
        public int FrameCount => Samples.Length / Channels;

        /// <summary>Creates an answer sound.</summary>
        /// <param name="samples">The interleaved samples; the length must be a multiple of <paramref name="channels"/>.</param>
        /// <param name="sampleRate">The sample rate in hertz.</param>
        /// <param name="channels">The channel count.</param>
        /// <exception cref="ArgumentNullException"><paramref name="samples"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The sample rate, channel count or sample length is invalid.</exception>
        public AnswerSoundPcm(float[] samples, int sampleRate, int channels)
        {
            if (samples is null)
            {
                throw new ArgumentNullException(nameof(samples));
            }
            else if (sampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "The sample rate must be positive.");
            }
            else if (channels <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(channels), channels, "The channel count must be positive.");
            }
            else if (samples.Length % channels != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(samples), samples.Length, "The sample length must be a multiple of the channel count.");
            }

            Samples = samples;
            SampleRate = sampleRate;
            Channels = channels;
        }
    }

    /// <summary>Everything an answer track plays, independent of any audio backend.</summary>
    public sealed class AnswerTrackContent
    {
        /// <summary>Gets the sample rate in hertz.</summary>
        public int SampleRate { get; }

        /// <summary>Gets the channel count.</summary>
        public int Channels { get; }

        /// <summary>Gets the length of the track in frames.</summary>
        public long FrameCount { get; }

        /// <summary>Gets the ordinary answer sound.</summary>
        public AnswerSoundPcm Normal { get; }

        /// <summary>Gets the mine answer sound.</summary>
        public AnswerSoundPcm Mine { get; }

        /// <summary>Gets the answer onsets, in output seconds.</summary>
        public AnswerSoundEvent[] Events { get; }

        /// <summary>Gets the delay added to every onset, in seconds; it compensates the backend's processing latency.</summary>
        public double DelaySeconds { get; }

        /// <summary>Creates track content.</summary>
        /// <param name="sampleRate">The sample rate in hertz.</param>
        /// <param name="channels">The channel count.</param>
        /// <param name="frameCount">The length of the track in frames.</param>
        /// <param name="normal">The ordinary answer sound, decoded to the track format.</param>
        /// <param name="mine">The mine answer sound, decoded to the track format.</param>
        /// <param name="events">The answer onsets in output seconds.</param>
        /// <param name="delaySeconds">The delay added to every onset, in seconds.</param>
        /// <exception cref="ArgumentNullException">A sound or the event array is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">A parameter is out of range.</exception>
        /// <exception cref="ArgumentException">A sound does not use the track format.</exception>
        public AnswerTrackContent(int sampleRate,
                                  int channels,
                                  long frameCount,
                                  AnswerSoundPcm normal,
                                  AnswerSoundPcm mine,
                                  AnswerSoundEvent[] events,
                                  double delaySeconds = 0)
        {
            if (sampleRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, "The sample rate must be positive.");
            }
            else if (channels <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(channels), channels, "The channel count must be positive.");
            }
            else if (frameCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(frameCount), frameCount, "The frame count must not be negative.");
            }
            else if (normal is null)
            {
                throw new ArgumentNullException(nameof(normal));
            }
            else if (mine is null)
            {
                throw new ArgumentNullException(nameof(mine));
            }
            else if (events is null)
            {
                throw new ArgumentNullException(nameof(events));
            }
            else if (normal.SampleRate != sampleRate || normal.Channels != channels)
            {
                throw new ArgumentException("The ordinary answer sound does not use the track format.", nameof(normal));
            }
            else if (mine.SampleRate != sampleRate || mine.Channels != channels)
            {
                throw new ArgumentException("The mine answer sound does not use the track format.", nameof(mine));
            }

            SampleRate = sampleRate;
            Channels = channels;
            FrameCount = frameCount;
            Normal = normal;
            Mine = mine;
            Events = events;
            DelaySeconds = delaySeconds;
        }

        /// <summary>Finds the frame at which an event starts, rounded the same way by every backend.</summary>
        /// <param name="answer">The event.</param>
        /// <param name="frame">Receives the onset; an event before the track starts with it.</param>
        /// <returns>False when the event starts behind the end of the track.</returns>
        internal bool TryGetOnsetFrame(AnswerSoundEvent answer, out long frame)
        {
            frame = Math.Max(0, (long)Math.Round((answer.Time + DelaySeconds) * SampleRate));
            return frame < FrameCount;
        }
    }
}
