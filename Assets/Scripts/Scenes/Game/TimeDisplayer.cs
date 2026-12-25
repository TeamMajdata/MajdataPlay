using Cysharp.Text;
using MajdataPlay.Buffers;
using MajdataPlay.Extensions;
using MajdataPlay.Numerics;
using MajdataPlay.Utils;
using System;
#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
#else
using TMPro;
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
using UnityEngine.UI;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game
{
#if GODOT
    /// <summary>Displays play time, remaining time and slider progress on the source controls.</summary>
    internal sealed class TimeDisplayer : IDisposable
#else
    [Il2CppSetOption(Option.NullChecks, false)]
    [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
    public class TimeDisplayer : MonoBehaviour
#endif
    {
        const string NEGATIVE_TIME_STRING = "-{0}:{1:00}:{2:000}";
        const string TIME_STRING = "{0}:{1:00}:{2:000}";

#if GODOT
        /// <summary>Current chart time including the source pre-roll sign.</summary>
        private readonly SceneText timeText;

        /// <summary>Remaining track time.</summary>
        private readonly SceneText rTimeText;

        /// <summary>Converted Slider fill.</summary>
        private readonly SceneGauge progress;
#else
        public TextMeshProUGUI timeText;
        public TextMeshProUGUI rTimeText;
        public Slider progress;

#endif
        TimeSpan _lastUpdateTime = TimeSpan.Zero;
        TimeSpan _audioTimeOffset = TimeSpan.Zero;
#if !GODOT
        GameInfo _gameInfo;
        INoteController _noteController;

#endif
        Utf16ValueStringBuilder _sb = ZString.CreateStringBuilder();

        readonly static Utf16PreparedFormat<int, int, int> NEGATIVE_TIME_FORMAT = ZString.PrepareUtf16<int, int, int>(NEGATIVE_TIME_STRING);
        readonly static Utf16PreparedFormat<int, int, int> TIME_FORMAT = ZString.PrepareUtf16<int, int, int>(TIME_STRING);

#if GODOT
        /// <summary>Binds the Game or View time section without changing its source layout.</summary>
        /// <param name="root">Converted Time control.</param>
        internal TimeDisplayer(Control root)
        {
            timeText = new SceneText(root.GetNode<Label>("TimeText"));
            rTimeText = new SceneText(root.GetNode<Label>("RTimeText"));
            progress = new SceneGauge(root.GetNode<Control>("Progress/Fill Area/Fill"));
            progress.value = 0;
        }

        /// <summary>Returns the original shared formatter's buffer.</summary>
        public void Dispose()
#else
        void Awake()
        {
            Majdata<TimeDisplayer>.Instance = this;
            _gameInfo = Majdata<GameInfo>.Instance!;

            //if(_gameInfo.Mode == GameMode.Practice)
            //{
            //    if (_gameInfo.TimeRange is Range<double> timeRange)
            //    {
            //        var startAt = timeRange.Start;
            //        startAt = Math.Max(startAt, 0);

            //        _audioTimeOffset = TimeSpan.FromSeconds(startAt);
            //    }
            //}
        }
        void Start()
        {
            _noteController = Majdata<INoteController>.Instance!;
            _lastUpdateTime = TimeSpan.FromSeconds(_noteController.ThisFrameSec) - _audioTimeOffset;
        }
        void OnDestroy()
#endif
        {
            _sb.Dispose();
        }

#if GODOT
        /// <summary>Publishes one frame from the host audio timeline to the original formatter.</summary>
        /// <param name="seconds">Chart time in seconds, negative during pre-roll.</param>
        /// <param name="duration">Active song length in seconds.</param>
        internal void OnPreUpdate(float seconds, double duration)
        {
            var audioLen = TimeSpan.FromSeconds(duration);
            var current = TimeSpan.FromSeconds(seconds) - _audioTimeOffset;
#else
        internal void OnPreUpdate()
        {
            // Lock AudioTime variable for real
            var audioLen = TimeSpan.FromSeconds(_noteController.AudioLength);
            var current = TimeSpan.FromSeconds(_noteController.ThisFrameSec) - _audioTimeOffset;
#endif
            var remaining = audioLen - current;
            var timeFormat = current.TotalSeconds < 0 ? NEGATIVE_TIME_FORMAT : TIME_FORMAT;

            if(_lastUpdateTime.TotalSeconds != current.TotalSeconds)
            {
                _sb.Clear();

                timeFormat.FormatTo(ref _sb, Mathf.Abs(current.Minutes), Mathf.Abs(current.Seconds), Mathf.Abs(current.Milliseconds));
                var a = _sb.AsArraySegment();
                timeText.SetCharArray(a.Array, a.Offset, a.Count);

                _sb.Clear();

                TIME_FORMAT.FormatTo(ref _sb, remaining.Minutes, remaining.Seconds, remaining.Milliseconds);
                var b = _sb.AsArraySegment();
                rTimeText.SetCharArray(b.Array, b.Offset, b.Count);

                _lastUpdateTime = current;
            }

            progress.value = ((float)(current.TotalMilliseconds / audioLen.TotalMilliseconds)).Clamp(0, 1);
        }
    }
}