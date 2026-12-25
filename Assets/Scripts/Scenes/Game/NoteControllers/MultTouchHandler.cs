using MajdataPlay.IO;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Utils;
using System.Runtime.CompilerServices;
#if !GODOT
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Controllers
{
#if GODOT
    /// <summary>Owns the source border queues for one Godot playfield.</summary>
    internal sealed class MultTouchHandler
    {
        /// <summary>Gets the current border states in sensor order.</summary>
        internal System.ReadOnlySpan<TouchBorder> Borders => _borders;
#else
    public class MultTouchHandler : MonoBehaviour
    {
        public GameObject BorderPrefab;
#endif
        TouchBorder[] _borders = new TouchBorder[33];

#if GODOT
        /// <summary>Creates the same channel set without instantiating Unity prefabs.</summary>
        internal MultTouchHandler()
#else
        private void Awake()
        {
            Majdata<MultTouchHandler>.Instance = this;
        }
        private void Start()
#endif
        {
            for (var i = 0; i < 33; i++)
            {
                var sensorType = (SensorArea)i;
#if GODOT
                var border = new TouchBorder();
#else
                var obj = Instantiate(BorderPrefab, transform);
                var border = obj.GetComponent<TouchBorder>();
#endif
                border.AreaPosition = sensorType;
#if GODOT
                border.Start();
#endif
                _borders[i] = border;
            }
        }
#if !GODOT
        private void OnDestroy()
        {
            Majdata<MultTouchHandler>.Free();
        }
#endif
        internal void Clear()
        {
            foreach (var border in _borders)
            {
                border.Clear();
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Register(SensorArea area, bool isEach, bool isBreak)
        {
            var border = _borders[(int)area];
            border.Add(isBreak, isEach);
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Unregister(SensorArea area)
        {
            var border = _borders[(int)area];
            border.Remove();
        }
    }
}