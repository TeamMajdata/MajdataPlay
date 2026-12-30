#if !UNITY_OPENHARMONY || UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
using ManagedBass;
#nullable enable
namespace MajdataPlay.IO
{
    /// <summary>Exposes a generated answer track to BASS as a seekable WAV file.</summary>
    /// <remarks>
    /// BASS calls the read and seek procedures from its decoder thread for the channel that owns this table. The table keeps
    /// its own file position, and every read renders exactly the bytes of the requested offset.
    /// </remarks>
    internal sealed class VirtualWavFileProcedures : FileProcedures
    {
        readonly AnswerTrackWav _wav;
        byte[] _buffer = Array.Empty<byte>();
        long _position;

        /// <summary>Creates the procedures for one track.</summary>
        /// <param name="wav">The generated WAV source.</param>
        /// <exception cref="ArgumentNullException"><paramref name="wav"/> is null.</exception>
        internal VirtualWavFileProcedures(AnswerTrackWav wav)
        {
            if (wav is null)
            {
                throw new ArgumentNullException(nameof(wav));
            }

            _wav = wav;
            Close = CloseProc;
            Length = LengthProc;
            Read = ReadProc;
            Seek = SeekProc;
        }

        void CloseProc(IntPtr user)
        {
        }

        long LengthProc(IntPtr user)
        {
            return _wav.Length;
        }

        int ReadProc(IntPtr buffer, int length, IntPtr user)
        {
            if (length <= 0)
            {
                return 0;
            }

            var remaining = _wav.Length - _position;
            if (remaining <= 0)
            {
                return 0;
            }

            var count = (int)Math.Min(length, remaining);
            if (_buffer.Length < count)
            {
                _buffer = new byte[count];
            }

            var read = _wav.Read(_position, _buffer.AsSpan(0, count));
            if (read <= 0)
            {
                return 0;
            }

            Marshal.Copy(_buffer, 0, buffer, read);
            _position += read;

            return read;
        }

        bool SeekProc(long offset, IntPtr user)
        {
            if (offset < 0 || offset > _wav.Length)
            {
                return false;
            }

            _position = offset;

            return true;
        }
    }
}
#endif
