using Cysharp.Threading.Tasks;
using MajdataPlay.Buffers;
using MajdataPlay.Collections;
#if !GODOT
using MajdataPlay.Editor;
#endif
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Numerics;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Scenes.Game.Notes.Slide;
using MajdataPlay.Settings;
using MajdataPlay.Utils;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#if GODOT
using Color = Godot.Color;
using Material = MajdataPlay.GodotPlayer.NoteMaterial;
using Mathf = Godot.Mathf;
using Vector3 = Godot.Vector3;
#else
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
using UnityEngine.Serialization;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Behaviours
{
#if GODOT
    internal abstract class SlideBase : NoteLongDrop, IDisposable
#else
    internal abstract class SlideBase : NoteLongDrop
#endif
    {
        const int SLIDE_BAR_MODE_SET_ALPHA = 1;
        const int SLIDE_BAR_MODE_SET_MATERIAL = 2;
        const int SLIDE_BAR_MODE_SET_ALPHA_AND_MATERIAL = 3;
        public IConnectableSlide? Parent => ConnectInfo.Parent;
        public ConnSlideInfo ConnectInfo
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set;
        } = new()
        {
            IsGroupPart = false,
            Parent = null
        };
        /// <summary>
        /// If all judgment areas have been completed, return True, otherwise False
        /// </summary>
        public bool IsFinished
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => QueueRemaining == 0;
        }
        /// <summary>
        /// Returns the number of unfinished judgment areas in the judgment queue
        /// </summary>
        public bool IsPendingFinish
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => QueueRemaining == 1;
        }
        /// <summary>
        /// 返回判定队列中未完成判定区的数量
        /// </summary>
        public int QueueRemaining
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                Span<int> reamaining = stackalloc int[3];
                var judgeQueues = JudgeQueues.AsSpan();
                for (var i = 0; i < judgeQueues.Length; i++)
                {
                    var queue = judgeQueues[i];
                    reamaining[i] = queue.Length;
                }
                return reamaining.Max();
            }
        }
        /// <summary>
        /// a timing of slide start
        /// </summary>
        public float StartTiming
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _startTiming;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => _startTiming = value;
        }
        public float ArriveTiming
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _startTiming + Length;
        }
        public bool IsJustR
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _isJustR;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => _isJustR = value;
        }
        public int EndPos
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _endPos;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                if (value.InRange(1, 8))
                {
                    _endPos = value;
                }
                else
                {
                    throw new ArgumentOutOfRangeException("End position must be between 1 and 8");
                }
            }
        }
        public int Multiple
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _multiple;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set => _multiple = value;
        }
        public string SlideType
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _slideType;
#if GODOT
            protected set => _slideType = value;
#endif
        }
        public float SlideLength
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _slideLength;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            protected set => _slideLength = value;
        }
        public bool IsSlideNoHead
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set;
        } = false;
        public bool IsSlideNoTrack
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get;
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set;
        } = false;
        protected readonly Memory<SlideArea>[] JudgeQueues = new Memory<SlideArea>[3]
        {
            Memory<SlideArea>.Empty,
            Memory<SlideArea>.Empty,
            Memory<SlideArea>.Empty
        }; // 判定队列

#if GODOT
        /// <summary>Gets the renderer bound to the queued slide in this frame.</summary>
        protected GodotPlayer.SlidePlayback Presentation => View.Slide!;

        /// <summary>Gets whether the loader has activated this slide in the playfield.</summary>
        internal bool Active { get; private set; }

        /// <summary>Gets or sets the result attached to the final segment.</summary>
        protected SlideOK? SlideOK
        {
            get => Presentation.Result;
            set => Presentation.Result = value;
        }

        /// <summary>Gets the bar sprite slots in source traversal order.</summary>
        protected PooledList<GodotPlayer.NoteSprite> SlideBarRenderers => Presentation.Bars;

        /// <summary>Gets the components normally attached to the track's child transforms.</summary>
        protected PooledList<GodotPlayer.NoteSprite> SlideBars => Presentation.Bars;

        /// <summary>Executes the source autoplay, area and star updates after all pre-update judgments.</summary>
        internal abstract void OnUpdate();

        /// <summary>Returns the table and geometry buffers at scene exit.</summary>
        public abstract void Dispose();
#else
        /// <summary>
        /// Slide star prefab
        /// <para>Readonly</para>
        /// </summary>
#if !GODOT
        [SerializeField]
        [FormerlySerializedAs("_slideStarPrefab")]
#endif
        protected GameObject SlideStarPrefab;
        /// <summary>
        /// Arrows
        /// </summary>
#if !GODOT
        [ReadOnlyField]
        [SerializeField]
#endif
        protected readonly PooledList<GameObject> SlideBars = new();
        /// <summary>
        /// Arrow Renderers
        /// </summary>
#if !GODOT
        [ReadOnlyField]
        [SerializeField]
#endif
        protected readonly PooledList<SpriteRenderer> SlideBarRenderers = new();
        protected readonly PooledList<Transform> SlideBarTransforms = new();
        /// <summary>
        /// Slide star
        /// </summary>
        protected readonly Memory<GameObject?> Stars = new GameObject?[3];
        protected readonly Memory<SpriteRenderer?> StarRenderers = new SpriteRenderer?[3];
        protected readonly Memory<Transform?> StarTransforms = new Transform?[3];

        protected SlideOK? SlideOK;
#endif

        protected float LastWaitTimeSec;

#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        protected float FadeInTiming = 0f;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        protected float FadeInCutoffTiming = 0f;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        protected float FadeInCompletedTiming = 0f;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        protected float FadeInDurationTimeSec = 0.2f;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        protected float FadeInMaxAlpha = 0.5f; // 淡入时最大不透明度

        protected int JudgeQueueLength = 0;
        protected int AutoplayLastAreaIndex = 0;
#if !GODOT
        [ReadOnlyField]
        [SerializeField]
#endif
        protected float AutoplayProgress = 0f;
        protected float DJAutoplayProgress = 0;

        /// <summary>Cached simulated touch callback for the source slide sampler.</summary>
        private Action<Vector3, float>? _simulateContact;

        /// <summary>Gets the callback that also records contacts in the Unity slide inspector.</summary>
        protected Action<Vector3, float> SimulateContact => _simulateContact ??= SlideDJAutoSimulateSensorPress;

        protected int LastHiddenSlideBarIndex = 0;
        // Flags
        protected bool IsCheckable = false;
        protected bool IsSoundPlayed = false;
        protected uint SlideBarFadeInFlag = 0;

#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        private int _multiple = 1;

        /// <summary>Gets the cached sensor reader for this note manager.</summary>
        private Func<SensorArea, SwitchStatus> ReadSensor => _readSensor ??= area => NoteManager.GetSensorStatusInThisFrame(area);

        /// <summary>Reuses the input callback across frames.</summary>
        private Func<SensorArea, SwitchStatus>? _readSensor;
        private SlideArea?[] _lastTriggerAreas = new SlideArea?[3];

        /// <summary>
        /// The touches DJAuto simulated in its latest run, as centre, radius and pressed sensor bits, recorded only in
        /// the Editor for the slide inspector.
        /// </summary>
        private readonly List<(Vector3 Position, float Radius, ulong PressedSensors)> _djAutoTouches = new();
        /// <summary>The frame of the latest DJAuto run in <see cref="_djAutoTouches"/>, or -1 before the first run.</summary>
        private int _djAutoTouchFrame = -1;

        public abstract void Init();
        protected void MineCheck()
        {
            if (!IsMine || IsJudged)
            {
                return;
            }
            if (ConnectInfo.IsGroupPartEnd || !ConnectInfo.IsConnSlide)
            {
                if (GetTimeSpanToJudgeTiming() >= 0)
                {
                    JudgeResult = JudgeGrade.Perfect;
                    IsJudged = true;
                    HideAllBar();
                }
                else
                {
                    Autoplay();
                }
            }
            else
            {
                if (GetRemainingTimeWithoutOffset() == 0)
                {
                    IsJudged = true;
                    ClearAllJudgeQueue();
                    HideAllBar();
                }
                else
                {
                    Autoplay();
                }
            }            
        }
        void ClearAllJudgeQueue()
        {
            for (var i = 0; i < JudgeQueues.Length; i++)
            {
                ref var queue = ref JudgeQueues[i];
                queue = Memory<SlideArea>.Empty;
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected virtual SensorCheckResult SensorCheck()
        {
            if (AutoplayMode == AutoplayModeOption.Enable || !IsCheckable)
            {
                return default;
            }
            else if (IsEnded || !IsInited)
            {
                return default;
            }
            else if (IsFinished)
            {
                return default;
            }
            Array.Clear(_lastTriggerAreas, 0, _lastTriggerAreas.Length);
            var isAnyAreaTriggered = false;
            for (var x = 0; x < JudgeQueues.Length; x++)
            {
                ref var queueMemory = ref JudgeQueues[x];
                if(queueMemory.IsEmpty)
                {
                    continue;
                }
                
                var triggered = SlideTable.Advance(ref queueMemory, ReadSensor);
                _lastTriggerAreas[x] = triggered;
                isAnyAreaTriggered |= triggered.HasValue;
            }
            return new()
            {
                IsAnyAreaTriggered = isAnyAreaTriggered,
                LastTriggerAreas = _lastTriggerAreas
            };
        }

#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected sealed override void Judge(float currentSec)
        {
            if (!ConnectInfo.IsGroupPartEnd && ConnectInfo.IsConnSlide)
            {
                return;
            }
            else if (IsJudged)
            {
                return;
            }
            // By Minepig
            var diffSec = currentSec - JudgeTimingWithOffset;
            var isFast = diffSec < 0;
            var diffMSec = MathF.Abs(diffSec) * 1000;
            JudgeDiff = diffSec * 1000;
            var result = NoteJudgment.Slide(diffSec, LastWaitTimeSec);
            ConvertJudgeGrade(ref result);
            JudgeResult = result;
            IsJudged = true;

            var remainingStartTime = ThisFrameSec - ConnectInfo.StartTiming;
            if (remainingStartTime < 0)
            {
                LastWaitTimeSec = MathF.Abs(remainingStartTime) / 2;
            }
            else if (diffMSec >= SLIDE_JUDGE_GOOD_AREA_MSEC && !isFast)
            {
                LastWaitTimeSec = 0.05f;
            }
            if (IsMine)
            {
                if (JudgeResult >= JudgeGrade.Perfect)
                {
                    JudgeResult = JudgeGrade.TooFast;
                }
                else
                {
                    JudgeResult = JudgeGrade.Miss;
                }
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void JudgeClassic(float currentSec)
        {
            if (!ConnectInfo.IsGroupPartEnd && ConnectInfo.IsConnSlide)
            {
                return;
            }
            else if (IsJudged)
            {
                return;
            }
            var diffSec = currentSec - JudgeTimingWithOffset;
            JudgeDiff = diffSec * 1000;
            var judge = NoteJudgment.ClassicSlide(diffSec);
            //MajDebug.Log($"Slide diff : {MathF.Round(diffMSec, 2)} ms");
            JudgeResult = judge;
            IsJudged = true;

            var remainingStartTime = ThisFrameSec - ConnectInfo.StartTiming;
            if (remainingStartTime < 0)
            {
                LastWaitTimeSec = MathF.Abs(remainingStartTime) / 2;
            }
            if (IsMine)
            {
                if (JudgeResult >= JudgeGrade.Perfect)
                {
                    JudgeResult = JudgeGrade.TooFast;
                }
                else
                {
                    JudgeResult = JudgeGrade.Miss;
                }
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void HideBar(int endIndex)
        {
            endIndex = endIndex - 1;       
            endIndex = Math.Min(endIndex, SlideBars.Count - 1);
            if (endIndex < LastHiddenSlideBarIndex)
            {
                return;
            }
            ref var slideBarRenderersRef = ref MemoryMarshal.GetReference(SlideBarRenderers.AsSpan());
            for (; LastHiddenSlideBarIndex <= endIndex; LastHiddenSlideBarIndex++)
            {
                ref var slideBarRenderer = ref Unsafe.Add(ref slideBarRenderersRef, LastHiddenSlideBarIndex);
                //_slideBarRenderers[i].forceRenderingOff = true;
                slideBarRenderer.enabled = false;
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [MemberNotNullWhen(true, "SlideOK")]
        protected bool PlaySlideOK(in NoteJudgeResult result)
        {
            if (SlideOK is null)
            {
                return false;
            }

            bool canPlay;
            canPlay = NoteEffectManager.CheckJudgeDisplaySetting(MajEnv.UserSettings.Judge.SlideJudgeType, result);

            return canPlay;
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void HideAllBar() => HideBar(int.MaxValue);
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void SetSlideBarAlpha(float alpha)
        {
            SetSlideBarRender(alpha, null, SLIDE_BAR_MODE_SET_ALPHA);
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void SetSlideBarMaterial(Material material)
        {
            SetSlideBarRender(0, material, SLIDE_BAR_MODE_SET_MATERIAL);
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void SetSlideBarAlphaAndMaterial(float alpha, Material material)
        {
            SetSlideBarRender(alpha, material, SLIDE_BAR_MODE_SET_ALPHA_AND_MATERIAL);
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void SetSlideBarRender(float alpha, Material? material, int setMode)
        {
            ref var rendererRef = ref MemoryMarshal.GetReference(SlideBarRenderers.AsSpan());
            var count = SlideBars.Count;
            var newColor = new Color(1f, 1f, 1f, alpha);
            for (var i = 0; i < count; i++)
            {
                ref var sr = ref Unsafe.Add(ref rendererRef, i);
                switch(setMode)
                {
                    case SLIDE_BAR_MODE_SET_ALPHA:
                        if (alpha <= 0f)
                        {
                            sr.enabled = false;
                        }
                        else
                        {
                            sr.enabled = true;
                            sr.color = newColor;
                        }
                        break;
                    case SLIDE_BAR_MODE_SET_MATERIAL:
                        sr.sharedMaterial = material;
                        break;
                    case SLIDE_BAR_MODE_SET_ALPHA_AND_MATERIAL:
                        if (alpha <= 0f)
                        {
                            sr.enabled = false;
                        }
                        else
                        {
                            sr.enabled = true;
                            sr.color = newColor;
                        }
                        sr.sharedMaterial = material;
                        break;
                }
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public sealed override void SetActive(bool state)
        {
            base.SetActive(state);
#else
        /// <summary>Applies the visibility of a source path to all of its converted sprite slots.</summary>
        /// <param name="state">Whether the track and its stars may be drawn.</param>
        internal void SetActive(bool state)
        {
            Active = state;
#endif
            ref var slideBarRenderersRef = ref MemoryMarshal.GetReference(SlideBarRenderers.AsSpan());
            var count = SlideBarRenderers.Count;
            for (var i = 0; i < count; i++)
            {
                ref var slideBarRenderer = ref Unsafe.Add(ref slideBarRenderersRef, i);
                slideBarRenderer.enabled = state;
            }
            SetStarActive(state);
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void SetStarActive(bool state)
        {
#if GODOT
            Presentation.Star.enabled = state;
#else
            var starRenderers = StarRenderers.Span;
            for (var i = 0; i < starRenderers.Length; i++)
            {
                var starRenderer = starRenderers[i];
                if (starRenderer is null)
                {
                    continue;
                }
                starRenderer.enabled = state;
            }
#endif
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected sealed override void PlaySFX()
        {
            if (!IsSoundPlayed)
            {
                AudioEffMana.PlaySlideSound(IsBreak);
                IsSoundPlayed = true;
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected sealed override void PlayJudgeSFX(in NoteJudgeResult judgeResult)
        {
            if (judgeResult.IsBreak && judgeResult.Grade == JudgeGrade.Perfect)
            {
                AudioEffMana.PlayBreakSlideEndSound();
            }
        }
        protected virtual void TooLateJudge()
        {
            if (IsJudged)
            {
                End();
                return;
            }
            else if (QueueRemaining == 1)
            {
                JudgeResult = JudgeGrade.LateGood;
            }
            else
            {
                JudgeResult = JudgeGrade.Miss;
            }
            ConvertJudgeGrade(ref JudgeResult);
            IsJudged = true;
            End();
        }
        protected virtual void End()
        {
            if (IsEnded)
            {
                return;
            }
            State = NoteStatus.End;
            if (Parent is not null && !Parent.IsEnded)
            {
                Parent.End();
            }

            SetActive(false);

            if (!ConnectInfo.IsConnSlide || ConnectInfo.IsGroupPartEnd)
            {
                ConvertJudgeGrade(ref JudgeResult);
                if (!ModInfo.SubdivideSlideJudgeGrade)
                {
                    JudgeGradeCorrection(ref JudgeResult);
                }
                var result = new NoteJudgeResult()
                {
                    Grade = JudgeResult,
                    Diff = JudgeDiff,
                    IsEX = IsEX,
                    IsBreak = IsBreak
                };
                // 只有组内最后一个Slide完成 才会显示判定条并增加总数
                ObjectCounter.ReportResult(this, result, Multiple);
                if (PlaySlideOK(result))
                {
                    SlideOK.PlayResult(result);
                }
#if GODOT
                View.Complete(result);
#endif
                PlayJudgeSFX(result);
            }
#if GODOT
            else
            {
                View.HideSegment();
            }
#endif
        }
        /// <summary>
        /// Connection Slide
        /// <para>强制完成该Slide</para>
        /// </summary>
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void ForceFinish()
        {
            if (!ConnectInfo.IsConnSlide || ConnectInfo.IsGroupPartEnd)
            { 
                return; 
            }
            HideAllBar();
            var emptyQueue = Memory<SlideArea>.Empty;
            for (var i = 0; i < 3; i++)
            { 
                JudgeQueues[i] = emptyQueue; 
            }
        }
        /// <summary>
        /// Captures the judge queues and the protected judgment state of the slide for the slide inspector.
        /// </summary>
        /// <returns>A new snapshot; capturing allocates, so only editor tools call this.</returns>
        internal SlideDebugInfo CaptureDebugInfo()
        {
            var queues = new List<SlideDebugInfo.QueueInfo>(JudgeQueues.Length);
            for (var i = 0; i < JudgeQueues.Length; i++)
            {
                var remaining = JudgeQueues[i];
                var initial = GetInitialJudgeQueue(i);
                if (remaining.Length > initial.Length)
                {
                    // 判定队列被直接替换过，只能把剩余的部分当作完整的队列
                    initial = remaining;
                }
                if (initial.IsEmpty)
                {
                    continue;
                }
                // 判定队列只会从头部切掉已经通过的判定区，所以剩余部分总是完整队列的后缀
                queues.Add(new SlideDebugInfo.QueueInfo(GetJudgeQueueName(i),
                                                        CaptureAreas(initial.Span),
                                                        initial.Length - remaining.Length));
            }
#if GODOT
            var arrowPositions = Presentation.CaptureArrowPositions();
#else
            var arrowPositions = new Vector3[SlideBarTransforms.Count];
            for (var i = 0; i < arrowPositions.Length; i++)
            {
                var arrowTransform = SlideBarTransforms[i];
                if (arrowTransform != null)
                {
                    arrowPositions[i] = arrowTransform.position;
                }
            }
#endif
            var (tableName, tableConst, tableClassicConst) = GetJudgeTableInfo();
            // 星星的移动不含判定偏移，所以用不含偏移的判定时机求正解帧时星星的位置
            var hasJudgeTiming = !ConnectInfo.IsConnSlide || ConnectInfo.IsGroupPartEnd;
#if GODOT
            var judgeFrameProgress = Length <= 0f ? 1f : Math.Clamp((JudgeTiming - StartTiming) / Length, 0f, 1f);
#else
            var judgeFrameProgress = Length <= 0f ? 1f : Mathf.Clamp01((JudgeTiming - StartTiming) / Length);
#endif

            return new SlideDebugInfo()
            {
                TableName = tableName,
                TableConst = tableConst,
                TableClassicConst = tableClassicConst,
                IsJudged = IsJudged,
                JudgeResult = JudgeResult,
                JudgeDiffMSec = JudgeDiff,
                LastWaitTimeSec = LastWaitTimeSec,
                HasJudgeTiming = hasJudgeTiming,
                JudgeFrameProgress = judgeFrameProgress,
                JudgeFrameStarPositions = hasJudgeTiming ? CaptureStarPositionsAt(judgeFrameProgress) : Array.Empty<Vector3>(),
                IsCheckable = IsCheckable,
                ArrowPositions = arrowPositions,
                HiddenArrowCount = LastHiddenSlideBarIndex,
                Queues = queues.ToArray(),
                AutoplayMode = AutoplayMode,
                IsDJAutoEnabled = AutoplayMode is AutoplayModeOption.DJAuto_TouchPanel_First or AutoplayModeOption.DJAuto_ButtonRing_First,
                DJAutoplayProgress = DJAutoplayProgress,
                DJAutoTouchFrame = _djAutoTouchFrame,
                DJAutoTouches = CaptureDJAutoTouches()
            };
        }
        /// <summary>Gets a judge queue as it was built, before the player passed any of its areas.</summary>
        /// <param name="index">The index of the queue in <see cref="JudgeQueues"/>.</param>
        /// <returns>The whole queue; the base implementation only knows the areas that are still waiting.</returns>
        private protected virtual Memory<SlideArea> GetInitialJudgeQueue(int index)
        {
            return JudgeQueues[index];
        }
        /// <summary>Gets the name the slide inspector shows for a judge queue.</summary>
        /// <param name="index">The index of the queue in <see cref="JudgeQueues"/>.</param>
        /// <returns>The queue name.</returns>
        private protected virtual string GetJudgeQueueName(int index)
        {
            return index == 0 ? "Judge queue" : $"Judge queue {index}";
        }
        /// <summary>Gets the name and the judgment constants of the judge table, for the slide inspector.</summary>
        /// <returns>The table name, empty when unknown or generated, and the modern and classic constants.</returns>
        private protected virtual (string Name, float Const, float ClassicConst) GetJudgeTableInfo()
        {
            return (string.Empty, 0f, 0f);
        }
        /// <summary>
        /// Gets where the stars are once they have moved a share of the path, so that the slide inspector can preview
        /// the judge frame of another slide constant.
        /// </summary>
        /// <param name="progress">How far along the path; values outside 0 to 1 are clamped.</param>
        /// <returns>The world position of each star, or an empty array before the path is built.</returns>
        internal Vector3[] CaptureStarPositionsAt(float progress)
        {
#if GODOT
            return GetStarPositionsAt(Math.Clamp(progress, 0f, 1f));
#else
            return GetStarPositionsAt(Mathf.Clamp01(progress));
#endif
        }
        /// <summary>Gets where the stars are once they have moved a share of the path, for the slide inspector.</summary>
        /// <param name="progress">How far along the path, from 0 to 1.</param>
        /// <returns>The world position of each star; the base implementation knows no path and returns an empty array.</returns>
        private protected virtual Vector3[] GetStarPositionsAt(float progress)
        {
            return Array.Empty<Vector3>();
        }
        /// <summary>Captures the areas of a judge queue together with the state of their sensors in this frame.</summary>
        /// <param name="areas">The areas of the queue as it was built.</param>
        /// <returns>The captured areas, in judgment order.</returns>
        private SlideDebugInfo.AreaInfo[] CaptureAreas(ReadOnlySpan<SlideArea> areas)
        {
            var result = new SlideDebugInfo.AreaInfo[areas.Length];
            for (var i = 0; i < areas.Length; i++)
            {
                var area = areas[i];
                var sensors = area.IncludedAreas.ToArray();
                var statuses = NoteManager is null ? Array.Empty<SwitchStatus>() : new SwitchStatus[sensors.Length];
                for (var j = 0; j < statuses.Length; j++)
                {
                    statuses[j] = NoteManager!.GetSensorStatusInThisFrame(sensors[j]);
                }
                result[i] = new SlideDebugInfo.AreaInfo()
                {
                    Sensors = sensors,
                    SensorStatuses = statuses,
                    Policy = area.Policy,
                    IsSkippable = area.IsSkippable,
                    IsOn = area.On,
                    IsFinished = area.IsFinished,
                    ArrowProgressWhenOn = area.ArrowProgressWhenOn,
                    ArrowProgressWhenFinished = area.ArrowProgressWhenFinished
                };
            }
            return result;
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void DestroyStars()
        {
            if (Stars.IsEmpty)
            {
                return;
            }
            SetStarActive(false);
            var stars = Stars.Span;
            var starTransforms = StarTransforms.Span;
            var starRenderers = StarRenderers.Span;
            for (var i = 0; i < 3; i++)
            {
                stars[i] = null;
                starTransforms[i] = null;
                starRenderers[i] = null;
            }
        }
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void SlideBarFadeIn()
        {
            if (SlideBarFadeInFlag == 1 || IsSlideNoTrack || !IsInited || IsEnded)
            {
                return;
            }
            var thisFrameSec = ThisFrameSec;
            if(thisFrameSec < FadeInTiming)
            {
                return;
            }

            if (thisFrameSec > FadeInCompletedTiming)
            {
                SlideBarFadeInFlag = 1;
                var breakMaterial = BreakMaterial;
#if GODOT
                if (IsBreak)
#else
                if (IsBreak && breakMaterial is not null)
#endif
                {
                    SetSlideBarRender(1f, breakMaterial, SLIDE_BAR_MODE_SET_ALPHA_AND_MATERIAL);
                }
                else
                {
                    SetSlideBarRender(1f, null, SLIDE_BAR_MODE_SET_ALPHA);
                }
            }
            else if (thisFrameSec > FadeInCutoffTiming)
            {
                SetSlideBarRender(FadeInMaxAlpha, null, SLIDE_BAR_MODE_SET_ALPHA);
            }
            else
            {
                var diff = FadeInCutoffTiming - thisFrameSec;
                var alpha = 1 - diff / FadeInDurationTimeSec;

                alpha *= FadeInMaxAlpha;
                SetSlideBarRender(alpha, null, SLIDE_BAR_MODE_SET_ALPHA);
            }
        }
#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void SlideDJAutoSimulateSensorPress(Vector3 cubeRay, float rad)
        {
#if GODOT
            var point = new Godot.Vector4(cubeRay.X, cubeRay.Y, cubeRay.Z, 0);
            var pressedSensors = NoteManager.SimulateSlidePress(point, rad);
#else
            var pressedSensors = NoteManager.SimulateSlidePress(cubeRay, rad);
#endif
            RecordDJAutoTouch(cubeRay, rad, pressedSensors);
        }
        /// <summary>
        /// Starts a new DJAuto run in the touch record of the slide inspector, dropping the touches of the previous run.
        /// Only the Editor records touches.
        /// </summary>
#if GODOT
        [System.Diagnostics.Conditional("TOOLS")]
#else
        [System.Diagnostics.Conditional("UNITY_EDITOR")]
#endif
        private protected void BeginDJAutoTouchRecord()
        {
            _djAutoTouches.Clear();
#if GODOT
            _djAutoTouchFrame = (int)Godot.Engine.GetProcessFrames();
#else
            _djAutoTouchFrame = Time.frameCount;
#endif
        }
        /// <summary>Adds a touch simulated by DJAuto to the touch record of the slide inspector. Only the Editor records touches.</summary>
        /// <param name="position">The world position of the touch centre.</param>
        /// <param name="radius">The touch radius passed to the touch panel sampling.</param>
        /// <param name="pressedSensors">The pressed sensors, one bit for each <see cref="SensorArea"/> value.</param>
#if GODOT
        [System.Diagnostics.Conditional("TOOLS")]
#else
        [System.Diagnostics.Conditional("UNITY_EDITOR")]
#endif
        private void RecordDJAutoTouch(Vector3 position, float radius, ulong pressedSensors)
        {
            _djAutoTouches.Add((position, radius, pressedSensors));
        }
        /// <summary>Captures the touches DJAuto simulated in its latest run.</summary>
        /// <returns>The touches in the order DJAuto pressed them.</returns>
        private SlideDebugInfo.DJAutoTouchInfo[] CaptureDJAutoTouches()
        {
            var result = new SlideDebugInfo.DJAutoTouchInfo[_djAutoTouches.Count];
            for (var i = 0; i < result.Length; i++)
            {
                var (position, radius, pressedSensors) = _djAutoTouches[i];
                var sensors = new List<SensorArea>();
                for (var sensor = SensorArea.A1; sensor <= SensorArea.E8; sensor++)
                {
                    if ((pressedSensors & (1UL << (int)sensor)) != 0)
                    {
                        sensors.Add(sensor);
                    }
                }
                // 采样按 FINGER_RADIUS_SEGMENT_LENGTH 的整数倍向外取圆环，最外圈会超出给定半径
                var ringCount = Mathf.Ceil(radius / InputManager.FINGER_RADIUS_SEGMENT_LENGTH);
                result[i] = new SlideDebugInfo.DJAutoTouchInfo()
                {
                    Position = position,
                    Radius = radius,
                    SampledRadius = ringCount * InputManager.FINGER_RADIUS_SEGMENT_LENGTH,
                    Sensors = sensors.ToArray()
                };
            }
            return result;
        }
        protected void JudgeGradeCorrection(ref JudgeGrade result)
        {
            NoteJudgment.CorrectSlideGrade(ref result);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected sealed override float GetRemainingTime() => GetRemainingTimeWithoutOffset();
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected sealed override float GetRemainingTimeWithoutOffset() => MathF.Max(ArriveTiming - ThisFrameSec, 0);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected sealed override float GetTimeSpanToArriveTiming() => ThisFrameSec - ArriveTiming;

#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        float _startTiming;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        bool _isJustR = false;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        int _endPos = 1;
#if !GODOT
        [SerializeField]
#endif
        string _slideType = string.Empty;
#if !GODOT
        [ReadOnlyField, SerializeField]
#endif
        float _slideLength = 0f;

        protected readonly ref struct SensorCheckResult
        {
            public bool IsAnyAreaTriggered { get; init; }
            public ReadOnlySpan<SlideArea?> LastTriggerAreas { get; init; }
        }
    }
}
