using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
#if !GODOT
using Unity.IL2CPP.CompilerServices;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Controllers
{
#if GODOT
    /// <summary>Dispatches the original slide result lifetime on the Godot frame loop.</summary>
    internal sealed class SlideOKUpdater : IDisposable
    {
        /// <summary>Next ordering index from the slide creation sequence.</summary>
        private int _order;

        /// <summary>Creates a result in the same order as the loader instantiates its slides.</summary>
        /// <param name="classic">Whether this path uses the classic animation.</param>
        /// <returns>The result registered with the source late update.</returns>
        internal SlideOK Create(bool classic)
        {
            var result = new SlideOK { CreationOrder = _order++, IsClassic = classic };
            _inactiveSlideOKs.Add(result);
            return result;
        }

        /// <summary>Returns both sets of results when the chart is retired.</summary>
        public void Dispose()
        {
            _activeSlideOKs.Dispose();
            _inactiveSlideOKs.Dispose();
        }
#else
    internal sealed class SlideOKUpdater : NoteUpdater<SlideOK>
    {
        const string UPDATER_NAME = "SlideOKUpdater";
        const string PRE_UPDATE_METHOD_NAME = UPDATER_NAME + ".PreUpdate";
        const string UPDATE_METHOD_NAME = UPDATER_NAME + ".Update";
        const string FIXED_UPDATE_METHOD_NAME = UPDATER_NAME + ".FixedUpdate";
        const string LATE_UPDATE_METHOD_NAME = UPDATER_NAME + ".LateUpdate";

#endif
        readonly PooledList<SlideOK> _activeSlideOKs = new();
        readonly PooledList<SlideOK> _inactiveSlideOKs = new();

#if !GODOT
        void Awake()
        {
            Majdata<SlideOKUpdater>.Instance = this;
        }
        void OnDestroy()
        {
            Majdata<SlideOKUpdater>.Free();
        }

        public override void Init()
        {
            base.Init();
            _inactiveSlideOKs.AddRange(NoteInstances.AsSpan());
        }
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void OnFixedUpdate()
        {

        }

#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void OnUpdate()
        {
#if !GODOT
            using (UnityProfiler.Create(UPDATE_METHOD_NAME))
#endif
            {
                ref var activatedSlideOKs = ref MemoryMarshal.GetReference(_activeSlideOKs.AsSpan());
                var slideOKCount = _activeSlideOKs.Count;
                for (var i = 0; i < slideOKCount; i++)
                {
                    ref readonly var instance = ref Unsafe.Add(ref activatedSlideOKs, i);
                    instance.OnUpdate();
                }
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void OnLateUpdate()
        {
#if !GODOT
            using (UnityProfiler.Create(LATE_UPDATE_METHOD_NAME))
#endif
            {
                var len = _activeSlideOKs.Count;
                for (var i = 0; i < len; i++)
                {
                    var instance = _activeSlideOKs[i];
                    if (instance.State == NoteStatus.End)
                    {
                        _activeSlideOKs.RemoveAt(i);
                        i--;
                        len--;
                        continue;
                    }
                }

                for (var i = 0; i < _inactiveSlideOKs.Count; i++)
                {
                    var instance = _inactiveSlideOKs[i];
                    if (instance.State == NoteStatus.Running)
                    {
                        _activeSlideOKs.Add(instance);
                        _inactiveSlideOKs.RemoveAt(i);
                        i--;
                    }
                }
            }
        }
    }
}
