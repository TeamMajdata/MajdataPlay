using System;
using System.Collections.Generic;
#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Renders the answer track to 16-bit PCM without any audio backend.</summary>
    /// <remarks>
    /// Every read is a pure function of its frame range, so a backend may read any range in any order. A later onset of the
    /// same sound truncates the tail of the previous one, which keeps the sounds from overlapping; the two sounds may still
    /// overlap each other.
    /// </remarks>
    public sealed class AnswerTrackRenderer : IWavPcmSource
    {
        readonly int _sampleRate;
        readonly int _channels;
        readonly long _frameCount;
        readonly float[] _mix;
        readonly KindStream _normal;
        readonly KindStream _mine;

        /// <summary>Creates a renderer.</summary>
        /// <param name="content">The track content to render.</param>
        /// <exception cref="ArgumentNullException"><paramref name="content"/> is null.</exception>
        public AnswerTrackRenderer(AnswerTrackContent content)
        {
            if (content is null)
            {
                throw new ArgumentNullException(nameof(content));
            }

            _sampleRate = content.SampleRate;
            _channels = content.Channels;
            _frameCount = content.FrameCount;
            _mix = new float[_channels];
            _normal = KindStream.Create(content.Events, AnswerSoundKind.Normal, content.Normal, content.DelaySeconds, _sampleRate, _frameCount, _channels);
            _mine = KindStream.Create(content.Events, AnswerSoundKind.Mine, content.Mine, content.DelaySeconds, _sampleRate, _frameCount, _channels);
        }

        /// <summary>Gets the sample rate in hertz.</summary>
        public int SampleRate => _sampleRate;

        /// <summary>Gets the channel count.</summary>
        public int Channels => _channels;

        /// <summary>Gets the length of the track in frames.</summary>
        public long FrameCount => _frameCount;

        /// <summary>Gets the number of bytes one frame occupies in the rendered PCM.</summary>
        public int FrameBytes => _channels * sizeof(short);

        /// <inheritdoc/>
        bool IWavPcmSource.IsFloat => false;

        /// <inheritdoc/>
        void IWavPcmSource.RenderPcm(long startFrame, int frameCount, Span<byte> destination)
        {
            RenderPcm16(startFrame, frameCount, destination);
        }

        /// <summary>Renders a range of the track to interleaved 16-bit PCM.</summary>
        /// <param name="startFrame">The first frame to render.</param>
        /// <param name="frameCount">The number of frames to render.</param>
        /// <param name="destination">The destination; it must hold <paramref name="frameCount"/> frames.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="startFrame"/> or <paramref name="frameCount"/> is negative.</exception>
        /// <exception cref="ArgumentException"><paramref name="destination"/> is too small.</exception>
        public void RenderPcm16(long startFrame, int frameCount, Span<byte> destination)
        {
            if (startFrame < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(startFrame), startFrame, "The start frame must not be negative.");
            }
            else if (frameCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(frameCount), frameCount, "The frame count must not be negative.");
            }
            else if (destination.Length < (long)frameCount * FrameBytes)
            {
                throw new ArgumentException("The destination is too small for the requested frames.", nameof(destination));
            }

            var normalRange = _normal.GetRange(startFrame, frameCount);
            var mineRange = _mine.GetRange(startFrame, frameCount);

            for (var i = 0; i < frameCount; i++)
            {
                Array.Clear(_mix, 0, _channels);
                var frame = startFrame + i;
                _normal.Mix(frame, normalRange, _mix);
                _mine.Mix(frame, mineRange, _mix);

                var offset = i * FrameBytes;
                for (var channel = 0; channel < _channels; channel++)
                {
                    var value = _mix[channel];
                    if (value > 1f)
                    {
                        value = 1f;
                    }
                    else if (value < -1f)
                    {
                        value = -1f;
                    }

                    var sample = (short)(value * short.MaxValue);
                    destination[offset] = (byte)sample;
                    destination[offset + 1] = (byte)(sample >> 8);
                    offset += sizeof(short);
                }
            }
        }

        /// <summary>Holds the starts, truncation ends and PCM of one answer sound.</summary>
        private sealed class KindStream
        {
            readonly long[] _starts;
            readonly long[] _ends;
            readonly float[] _samples;
            readonly int _sampleFrames;
            readonly int _channels;
            readonly int _maxLengthFrames;

            private KindStream(long[] starts, long[] ends, float[] samples, int sampleFrames, int channels, int maxLengthFrames)
            {
                _starts = starts;
                _ends = ends;
                _samples = samples;
                _sampleFrames = sampleFrames;
                _channels = channels;
                _maxLengthFrames = maxLengthFrames;
            }

            internal static KindStream Create(AnswerSoundEvent[] events,
                                              AnswerSoundKind kind,
                                              AnswerSoundPcm pcm,
                                              double delaySeconds,
                                              int sampleRate,
                                              long frameCount,
                                              int channels)
            {
                var starts = new List<long>(events.Length);
                foreach (var @event in events)
                {
                    if (@event.Kind != kind)
                    {
                        continue;
                    }

                    var frame = (long)Math.Round((@event.Time + delaySeconds) * sampleRate);
                    if (frame < 0)
                    {
                        frame = 0;
                    }
                    if (frame >= frameCount)
                    {
                        continue;
                    }

                    starts.Add(frame);
                }

                if (starts.Count == 0 || pcm.FrameCount == 0)
                {
                    return new KindStream(Array.Empty<long>(), Array.Empty<long>(), pcm.Samples, pcm.FrameCount, channels, pcm.FrameCount);
                }

                starts.Sort();
                var ends = new long[starts.Count];
                for (var i = 0; i < starts.Count; i++)
                {
                    var start = starts[i];
                    var end = Math.Min(start + pcm.FrameCount, frameCount);
                    if (i + 1 < starts.Count)
                    {
                        // The next onset of the same sound restarts it, exactly like a re-triggered one-shot channel.
                        end = Math.Min(end, starts[i + 1]);
                    }

                    ends[i] = Math.Max(start, end);
                }

                return new KindStream(starts.ToArray(), ends, pcm.Samples, pcm.FrameCount, channels, pcm.FrameCount);
            }

            internal MixRange GetRange(long startFrame, int frameCount)
            {
                if (_starts.Length == 0 || frameCount == 0)
                {
                    return default;
                }

                var from = startFrame - _maxLengthFrames;
                var to = startFrame + frameCount;
                return new MixRange(LowerBound(from), LowerBound(to));
            }

            internal void Mix(long frame, MixRange range, float[] destination)
            {
                for (var i = range.Start; i < range.End; i++)
                {
                    var start = _starts[i];
                    if (start > frame)
                    {
                        break;
                    }

                    if (_ends[i] <= frame)
                    {
                        continue;
                    }

                    var sourceFrame = frame - start;
                    if (sourceFrame >= _sampleFrames)
                    {
                        continue;
                    }

                    var source = (int)sourceFrame * _channels;
                    for (var channel = 0; channel < _channels; channel++)
                    {
                        destination[channel] += _samples[source + channel];
                    }
                }
            }

            int LowerBound(long frame)
            {
                var low = 0;
                var high = _starts.Length;
                while (low < high)
                {
                    var middle = low + ((high - low) >> 1);
                    if (_starts[middle] < frame)
                    {
                        low = middle + 1;
                    }
                    else
                    {
                        high = middle;
                    }
                }

                return low;
            }
        }

        /// <summary>Half-open index range of the onsets that may overlap one render range.</summary>
        private readonly struct MixRange
        {
            internal MixRange(int start, int end)
            {
                Start = start;
                End = end;
            }

            internal int Start { get; }

            internal int End { get; }
        }
    }
}
