using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.IO
{
    public abstract class AudioSampleWrap : IDisposable, IPausableSoundProvider
    {
        public readonly static AudioSampleWrap Empty = new EmptyAudioSample()
        {
            CanSeek = true,
        };

        public string Name { get; set; }
        public abstract bool IsEmpty { get; }
        public SFXSampleType SampleType { get; set; }
        public abstract bool IsPlaying { get; }
        public abstract float Volume { get; set; }
        public abstract float Speed { get; set; }
        public abstract double CurrentSec { get; set; }
        public abstract TimeSpan Length { get; }
        public abstract bool IsLoop { get; set; }
        public bool CanSeek { get; protected init; }

        /// <summary>Gets the PCM format the sample decodes to, or an invalid format when the backend cannot report it.</summary>
        public virtual AudioTrackFormat SourceFormat => default;

        /// <summary>Gets a value indicating whether the backend can change the playback speed without changing pitch.</summary>
        public virtual bool SupportsSpeedChange => false;

        /// <summary>Gets the position that is currently being heard, in source seconds.</summary>
        /// <param name="seconds">The heard position in source seconds when the backend reports one.</param>
        /// <returns>True when the backend can report the position that is currently being heard.</returns>
        public virtual bool TryGetHeardPosition(out double seconds)
        {
            seconds = 0;
            return false;
        }

        protected bool _isDisposed = false;

        public abstract void Play();
        public abstract void Pause();
        public abstract void Stop();
        public abstract void PlayOneShot();
        public abstract void SetVolume(float volume);
        public abstract void Dispose();
        public abstract ValueTask DisposeAsync();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void ThrowIfDisposed()
        {
            if(_isDisposed)
            {
                throw new ObjectDisposedException(GetType().Name);
            }
        }
        protected void ThrowIfCanSeekNotSupported()
        {
            if(!CanSeek)
            {
                throw new NotSupportedException("\"Seek\" is not supported for this sample");
            }
        }
        sealed class EmptyAudioSample : AudioSampleWrap
        {
            public override bool IsEmpty => true;

            public override bool IsPlaying => true;

            public override float Volume
            {
                get => 1;
                set
                {

                }
            }
            public override float Speed
            {
                get => 1;
                set
                {

                }
            }
            public override double CurrentSec
            {
                get => 0;
                set
                {

                }
            }

            public override TimeSpan Length => TimeSpan.Zero;

            public override bool IsLoop
            {
                get => false;
                set
                {

                }
            }
            public override void Dispose() { }
            public override ValueTask DisposeAsync() 
            {
                return new ValueTask(Task.CompletedTask);
            }
            public override void Pause() { }
            public override void Play() { }
            public override void PlayOneShot() { }
            public override void SetVolume(float volume) { }
            public override void Stop() { }
        }
    }
}