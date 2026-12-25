#nullable enable
using System.Collections.Generic;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Orders the notes of one canvas layer by the depth assigned by NoteHelper.Sorting.</summary>
    /// <typeparam name="TNote">Object issuing the draw commands.</typeparam>
    internal sealed class DepthQueue<TNote>
    {
        /// <summary>Queued notes from the farthest to the nearest.</summary>
        private readonly List<(float Depth, TNote Note)> _items = new();

        /// <summary>Gets the number of queued notes.</summary>
        internal int Count => _items.Count;

        /// <summary>Gets a queued note in drawing order.</summary>
        /// <param name="index">Zero-based position from the back.</param>
        internal TNote this[int index] => _items[index].Note;

        /// <summary>Removes the notes of the previous frame while keeping the buffer.</summary>
        internal void Clear()
        {
            _items.Clear();
        }

        /// <summary>Inserts a note behind all nearer notes and in front of others at the same depth.</summary>
        /// <param name="note">The visible note.</param>
        /// <param name="depth">Its original local depth, smaller when nearer.</param>
        internal void Add(TNote note, float depth)
        {
            var index = _items.Count;
            while (index > 0 && _items[index - 1].Depth < depth)
            {
                index--;
            }
            _items.Insert(index, (depth, note));
        }
    }
}
