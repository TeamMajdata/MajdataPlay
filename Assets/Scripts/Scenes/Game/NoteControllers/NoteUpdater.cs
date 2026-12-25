using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
#if !GODOT
using MajdataPlay.Editor;
#endif
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
#if !GODOT
using UnityEngine;
using UnityEngine.Serialization;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Controllers
{
#if GODOT
    internal abstract class NoteUpdater<TNote> where TNote : IStateful<NoteStatus>
    {
        /// <summary>Collects the actual pool slots in their original instantiation order.</summary>
        /// <param name="capacity">Maximum simultaneous instances of the source note type.</param>
        /// <param name="factory">Attaches a newly constructed behaviour to its Godot view.</param>
        /// <returns>The instance array also used to populate the pool's idle bucket.</returns>
        internal TNote[] Init(int capacity, Func<TNote> factory)
        {
            NoteInstances = new TNote[capacity];
            for (var i = 0; i < NoteInstances.Length; i++)
            {
                NoteInstances[i] = factory();
            }
            return NoteInstances;
        }

        /// <summary>Releases references to all slots of a retired pool.</summary>
        internal void Clear()
        {
            NoteInstances = Array.Empty<TNote>();
        }
#else
    internal abstract class NoteUpdater<TNote> : MonoBehaviour where TNote : IStateful<NoteStatus>
    {
        [field: SerializeField, ReadOnlyField]
        public double PreUpdateElapsedMs 
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            protected set; 
        }
        public double UpdateElapsedMs
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            protected set;
        }
        public double FixedUpdateElapsedMs
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            protected set;
        }
        public double LateUpdateElapsedMs
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            protected set;
        }

        [SerializeField]
        [FormerlySerializedAs("noteListRoot")]
        Transform _noteListRoot;

#endif
        protected TNote[] NoteInstances = Array.Empty<TNote>();


#if !GODOT
        public virtual void Init()
        {
            var noteCount = _noteListRoot.childCount;
            using var noteInstances = new PooledList<TNote>(noteCount);
            for (var i = 0; i < noteCount; i++)
            {
                var noteObject = _noteListRoot.GetChild(i);
                var noteInstance = noteObject.GetComponent<TNote>();

                if (noteInstance == null)
                {
                    MajDebug.LogDebug($"Child GameObject '{noteObject.name}' (index {i}) under '{_noteListRoot.name}' is missing required component '{typeof(TNote).FullName}'.");
                    continue;
                }
                noteInstances.Add(noteInstance);
            }
            NoteInstances = noteInstances.ToArray();
        }
#endif
    }
}
