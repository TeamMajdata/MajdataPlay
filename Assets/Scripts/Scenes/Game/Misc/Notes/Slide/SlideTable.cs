using MajdataPlay.Buffers;
using MajdataPlay.IO;
using System;
using System.Runtime.CompilerServices;

#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Slide
{
    public class SlideTable : IDisposable
    {
        public string? Name { get; init; }
        public Memory<SlideArea> JudgeQueue
        {
            get
            {
                ThrowIfDisposed();
                return _judgeQueue;
            }
        }
        public float Const { get; init; }
        public float ClassicConst { get; init; }

        bool _isDisposed = false;
        readonly Memory<SlideArea> _judgeQueue;
        readonly PooledArray<SlideArea> _rentedArray;

        ~SlideTable()
        {
            Dispose();
        }
        public SlideTable(PooledArray<SlideArea> rentedArray, int length)
        {
            _rentedArray = rentedArray;
            _judgeQueue = rentedArray.AsMemory(0, length);
        }
        /// <summary>Consumes the active sensor area and its skippable successor for one frame.</summary>
        /// <param name="queueMemory">The remaining slice of the table, advanced as areas finish.</param>
        /// <param name="readSensor">Reads one sensor from the current input snapshot.</param>
        /// <returns>The last area triggered, or null if no arrows changed.</returns>
        internal static SlideArea? Advance(ref Memory<SlideArea> queueMemory, Func<SensorArea, SwitchStatus> readSensor)
        {
            SlideArea? triggered = null;
            while (!queueMemory.IsEmpty)
            {
                var queue = queueMemory.Span;
                ref var first = ref queue[0];
                ref SlideArea second = ref Unsafe.NullRef<SlideArea>();
                var fAreas = first.IncludedAreas;

                if (queue.Length >= 2)
                {
                    second = ref queue[1];
                }

                for (var i = 0; i < fAreas.Length; i++)
                {
                    var area = fAreas[i];
                    var sensorState = readSensor(area);
                    first.Check(area, sensorState);
                }

                // Check the second area

                if (!Unsafe.IsNullRef(ref second) && (first.IsSkippable || first.On))
                {
                    var sAreas = second.IncludedAreas;

                    for (var i = 0; i < sAreas.Length; i++)
                    {
                        var area = sAreas[i];
                        var sensorState = readSensor(area);
                        second.Check(area, sensorState);
                    }

                    if (second.IsFinished)
                    {
                        queueMemory = queueMemory.Slice(2);
                        triggered = second;
                        continue;
                    }
                    else if (second.On)
                    {
                        queueMemory = queueMemory.Slice(1);
                        triggered = second;
                        continue;
                    }
                }

                // Finally check the first area

                if (first.IsFinished)
                {
                    queueMemory = queueMemory.Slice(1);
                    triggered = first;
                }
                else if (first.On)
                {
                    triggered = first;
                }
                break;
            }
            return triggered;
        }

        public void Mirror()
        {
            ThrowIfDisposed();
            var areas = JudgeQueue.Span;
            for (var i = 0; i < areas.Length; i++)
            {
                ref var area = ref areas[i];
                area.Mirror(SensorArea.A1);
            }
        }
        public void Diff(int diff)
        {
            ThrowIfDisposed();
            var areas = JudgeQueue.Span;
            for (var i = 0; i < areas.Length; i++)
            {
                ref var area = ref areas[i];
                area.Diff(diff);
            }
        }
        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }
            _isDisposed = true;
            var areas = _judgeQueue.Span;
            for (var i = 0; i < areas.Length; i++)
            {
                ref var area = ref areas[i];
                area.Dispose();
            }
            _rentedArray.Dispose();
        }
        public void ThrowIfDisposed()
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(nameof(SlideTable), $"The {nameof(SlideTable)} has been disposed.");
            }
        }
    }
}
