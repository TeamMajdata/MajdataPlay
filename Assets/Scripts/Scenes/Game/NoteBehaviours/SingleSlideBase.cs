using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
#if !GODOT
using MajdataPlay.Editor;
#endif
using MajdataPlay.Numerics;
using MajdataPlay.Scenes.Game.Notes.Slide;
using MajdataPlay.Scenes.Game.Utils;
using MajdataPlay.Settings;
using System;
using System.Runtime.CompilerServices;
#if GODOT
using Color = Godot.Color;
using Material = MajdataPlay.GodotPlayer.NoteMaterial;
using Quaternion = Godot.Quaternion;
using Vector3 = Godot.Vector3;
#else
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Behaviours
{
    internal abstract class SingleSlideBase : SlideBase
    {
#if !GODOT
        [field: SerializeField]
        [field: ReadOnlyField]
#endif
        public bool IsMirror { get; set; }

        protected PooledList<Vector3> StarPositions = new();
#if GODOT
        /// <summary>Gets the star center from the source path at the current frame's progress.</summary>
        internal Vector3 DisplayPosition => Presentation.Star.localPosition;

        /// <summary>Gets the interpolated star rotation in Unity's Y-up plane.</summary>
        internal Quaternion DisplayRotation { get; private set; } = Quaternion.Identity;

        /// <summary>Converts the Z rotation and the source star sprite's 18 degree alignment.</summary>
        /// <param name="degrees">Rotation of the corresponding slide arrow.</param>
        /// <returns>The quaternion applied to this point of the star path.</returns>
        protected static Quaternion StarAngle(float degrees)
        {
            return new Quaternion(Vector3.Back, Godot.Mathf.DegToRad(degrees + 18f));
        }
#endif
        protected PooledList<Quaternion> StarRotations = new();
#if !GODOT
        protected SpriteRenderer StarRenderer;
#endif

#if GODOT
        /// <summary>Table assigned by the loader before the source update callbacks run.</summary>
        protected SlideTable Table = null!;
#else
        protected SlideTable Table;
#endif

        protected float DJAutoplayRatio = 1;

        /// <summary>Reuses the slide's original position sampler between frames.</summary>
        private System.Func<float, Vector3>? _positionAtProgress;

#if GODOT
        /// <summary>Original half turn used by mirrored slide stars.</summary>
        protected static readonly Quaternion s_Z180Rotation = new(Vector3.Back, Godot.Mathf.Pi);
#else
        protected static readonly Quaternion s_Z180Rotation = Quaternion.Euler(0f, 0f, 180f);
#endif

#if GODOT
        /// <inheritdoc/>
        internal override void OnPreUpdate()
#else
        [OnPreUpdate]
        internal void OnPreUpdate()
#endif
        {
#if !GODOT
            using (UnityProfiler.Create("SlideDrop.OnPreUpdate"))
#endif
            {
                SlideBarFadeIn();
                SlideCheck();
            }
        }
#if GODOT
        /// <inheritdoc/>
        internal override void OnUpdate()
#else
        [OnUpdate]
        internal void OnUpdate()
#endif
        {
#if !GODOT
            using (UnityProfiler.Create("SlideDrop.OnUpdate"))
#endif
            {
#if !GODOT
                var starTransform = StarTransforms.Span[0];
#endif

                AutoplayUpdate();
                SensorCheck();
                MineCheck();

                switch (State)
                {
                    case NoteStatus.Inited:
                        SetStarActive(false);
                        if (ThisFrameSec - Timing > 0)
                        {
                            if (!(ConnectInfo.IsConnSlide && !ConnectInfo.IsGroupPartHead))
                            {
                                SetStarActive(true);
                            }

#if GODOT
                            Presentation.Star.localPosition = StarPositions[0];
#else
                            StarRenderer.color = new Color(1, 1, 1, 0);
                            starTransform.localScale = new Vector3(0, 0, 1);
                            NoteHelper.Sorting.SetPosition(starTransform, StarPositions[0]);
#endif
                            ApplyStarRotation(StarRotations[0]);
                            State = NoteStatus.Scaling;
                            goto case NoteStatus.Scaling;
                        }
                        break;
                    case NoteStatus.Scaling:
                        var timing = ThisFrameSec - StartTiming;
                        if (timing > 0f)
                        {
#if GODOT
                            Presentation.ShowStar(1f, 1.5f);
#else
                            StarRenderer.color = new Color(1, 1, 1, 1);
                            if (!IsSlideNoHead)
                            {
                                starTransform.localScale = new Vector3(1.5f, 1.5f, 1.5f);
                            }
                            SetStarActive(true);

#endif
                            State = NoteStatus.Running;
                            goto case NoteStatus.Running;
                        }
                        if (ConnectInfo.IsConnSlide && !ConnectInfo.IsGroupPartHead)
                        {
                            return;
                        }
                        else if (IsSlideNoHead)
                        {
                            return;
                        }
                        // 只有当它是一个起点Slide（而非Slide Group中的子部分）的时候，才会有开始的星星渐入动画
                        var alpha = (1f - -timing / (StartTiming - Timing)).Clamp(0, 1);

#if !GODOT
                        StarRenderer.color = new Color(1, 1, 1, alpha);
#endif
                        if (IsClassic)
                        {
                            var scale = 1 + alpha / 2;
#if GODOT
                            Presentation.ShowStar(alpha, scale);
#else
                            starTransform.localScale = new Vector3(scale, scale, scale);
#endif
                        }
                        else
                        {
#if GODOT
                            Presentation.ShowStar(alpha, alpha + 0.5f);
#else
                            starTransform.localScale = new Vector3(alpha + 0.5f, alpha + 0.5f, alpha + 0.5f);
#endif
                        }
                        break;
                    case NoteStatus.Running:
                        var remaingTimeWithoutOffset = GetRemainingTimeWithoutOffset();
                        if (remaingTimeWithoutOffset == 0)
                        {
#if GODOT
                            Presentation.Progress = 1;
                            Presentation.Star.localPosition = StarPositions[StarPositions.Count - 1];
#else
                            NoteHelper.Sorting.SetPosition(starTransform, StarPositions[StarPositions.Count - 1]);
#endif
                            ApplyStarRotation(StarRotations[StarRotations.Count - 1]);
                            if (ConnectInfo.IsConnSlide && !ConnectInfo.IsGroupPartEnd)
                            {
#if GODOT
                                SetStarActive(false);
#else
                                DestroyStars();
#endif
                            }
                            State = NoteStatus.Arrived;
                            goto case NoteStatus.Arrived;
                        }
                        var process = ((Length - remaingTimeWithoutOffset) / Length).Clamp(0, 1);
#if GODOT
                        Presentation.Progress = process;
#endif
                        var indexProcess = (StarPositions.Count - 1) * process;
                        var index = (int)indexProcess;
                        var pos = indexProcess - index;

                        var a = StarPositions[index];
                        var b = StarPositions[index + 1];
#if GODOT
                        Presentation.Star.localPosition = a.Lerp(b, pos);
                        var newRotation = StarRotations[index].Slerp(StarRotations[index + 1], pos);
#else
                        var newPosition = Vector3.LerpUnclamped(a, b, pos);
                        var newRotation = Quaternion.SlerpUnclamped(
                            StarRotations[index],
                            StarRotations[index + 1],
                            pos
                        );
                        NoteHelper.Sorting.SetPosition(starTransform, newPosition);
#endif
                        ApplyStarRotation(newRotation);
                        break;
                    case NoteStatus.Arrived:
                        break;
                }
            }
        }
        protected void SlideCheck()
        {
            var thisFrameSec = ThisFrameSec;
            var startTiming = thisFrameSec - Timing;
            var tooLateTiming = StartTiming + _length + (SLIDE_JUDGE_GOOD_AREA_MSEC / 1000) + MathF.Min(USERSETTING_JUDGE_OFFSET_SEC, 0);
            var isTooLate = thisFrameSec - tooLateTiming > 0;

            if (!IsCheckable)
            {
                if (ConnectInfo.IsGroupPart)
                {
                    if (ConnectInfo.IsGroupPartHead && startTiming >= -0.05f)
                    {
                        IsCheckable = true;
                    }
                    else if (!ConnectInfo.IsGroupPartHead)
                    {
                        IsCheckable = ConnectInfo.ParentFinished || ConnectInfo.ParentPendingFinish;
                    }
                }
                else if (startTiming >= -0.05f)
                {
                    IsCheckable = true;
                }
            }

            var isJudgable = ConnectInfo.IsGroupPartEnd || !ConnectInfo.IsConnSlide;

            if (isJudgable)
            {
                if (!IsJudged)
                {
                    if (IsFinished)
                    {
                        HideAllBar();
                        if (IsClassic)
                        {
                            JudgeClassic(thisFrameSec - USERSETTING_TOUCHPANEL_OFFSET_SEC);
                        }
                        else
                        {
                            Judge(thisFrameSec - USERSETTING_TOUCHPANEL_OFFSET_SEC);
                        }
                        return;
                    }
                    else if (isTooLate)
                    {
                        TooLateJudge();
                    }
                }
                else
                {
                    if (LastWaitTimeSec <= 0)
                    {
                        End();
                    }
                    else
                    {
                        LastWaitTimeSec -= MajTimeline.DeltaTime;
                    }
                }
            }
        }

        /// <summary>
        /// 判定队列检查
        /// </summary>
        protected override SensorCheckResult SensorCheck()
        {
            var result = base.SensorCheck();
            if (result.IsAnyAreaTriggered)
            {
                var canPlaySFX = ConnectInfo.IsGroupPartHead || !ConnectInfo.IsConnSlide;
                if (result.LastTriggerAreas[0] is SlideArea area)
                {
                    if (canPlaySFX && area.On)
                    {
                        PlaySFX();
                    }
                    if(area.IsFinished)
                    {
                        HideBar(area.ArrowProgressWhenFinished);
                    }
                    else if(area.On)
                    {
                        HideBar(area.ArrowProgressWhenOn);
                    }
                }
                if (Parent is not null)
                {
                    if (!ConnectInfo.ParentFinished)
                    {
                        Parent.ForceFinish();
                    }
                }
            }
            return result;
        }
        /// <summary>Gets the judge queue of the table, before the player passed any of its areas.</summary>
        /// <param name="index">The index of the queue; a single slide only uses queue 0.</param>
        /// <returns>The whole queue of the table, or the base result before the table exists.</returns>
        private protected override Memory<SlideArea> GetInitialJudgeQueue(int index)
        {
            if (index != 0 || Table is null)
            {
                return base.GetInitialJudgeQueue(index);
            }
            return Table.JudgeQueue;
        }
        /// <summary>Gets where the star is once it has moved a share of the path, as the star movement places it.</summary>
        /// <param name="progress">How far along the path, from 0 to 1.</param>
        /// <returns>The star position, or an empty array before the path is built.</returns>
        private protected override Vector3[] GetStarPositionsAt(float progress)
        {
            if (StarPositions.Count < 2)
            {
                return base.GetStarPositionsAt(progress);
            }
            return new[] { GetPositionFromProgress(progress) };
        }
        /// <summary>Gets the name and the judgment constants of the table.</summary>
        /// <returns>The table name, empty for a generated table, and the modern and classic constants.</returns>
        private protected override (string Name, float Const, float ClassicConst) GetJudgeTableInfo()
        {
            if (Table is null)
            {
                return base.GetJudgeTableInfo();
            }
            return (Table.Name ?? string.Empty, Table.Const, Table.ClassicConst);
        }
        protected void AutoplayUpdate()
        {
            if (!IsAutoplay || IsMine)
            {
                return;
            }
            switch (State)
            {
                case NoteStatus.Running:
                case NoteStatus.Arrived:
                    break;
                default:
                    return;
            }
            switch (AutoplayMode)
            {
                case AutoplayModeOption.Enable:
                    Autoplay();
                    break;
                case AutoplayModeOption.DJAuto_TouchPanel_First:
                case AutoplayModeOption.DJAuto_ButtonRing_First:
                    DJAutoplay();
                    break;
            }
        }
        protected override void Autoplay()
        {
            var process = ((Length - GetRemainingTimeWithoutOffset()) / Length).Clamp(0, 1);
            ref var queueMemory = ref JudgeQueues[0];
            var canPlaySFX = ConnectInfo.IsGroupPartHead || !ConnectInfo.IsConnSlide;
            if (queueMemory.IsEmpty)
            {
                return;
            }
            else if (process >= 1)
            {
                HideAllBar();
                var autoplayGrade = AutoplayGrade;
                if (((int)autoplayGrade).InRange(0, 14))
                {
                    JudgeResult = autoplayGrade;
                }
                else
                {
                    JudgeResult = (JudgeGrade)Randomizer.Next(0, 15);
                }
                IsJudged = true;
                LastWaitTimeSec = 0;
                JudgeDiff = JudgeResult switch
                {
                    < JudgeGrade.Perfect => 1,
                    > JudgeGrade.Perfect => -1,
                    _ => 0
                };
                return;
            }
            else if (process > 0 && canPlaySFX)
            {
                PlaySFX();
            }
            var areaIndex = (int)(process * JudgeQueueLength);
            if (areaIndex < 0)
            {
                return;
            }
            var lastAreaIndex = AutoplayLastAreaIndex;
            if (lastAreaIndex != areaIndex)
            {
                AutoplayLastAreaIndex = areaIndex;
                var remaining = JudgeQueueLength - areaIndex;
                var indexDelta = queueMemory.Length - remaining;
                if (indexDelta > 0)
                {
                    var queue = queueMemory.Span;
                    queueMemory = queueMemory.Slice(indexDelta);
                    HideBar(queue[0].ArrowProgressWhenFinished);
                }
            }

        }
        protected virtual void DJAutoplay()
        {
            BeginDJAutoTouchRecord();
            if (IsFinished)
            {
                return;
            }
            var currentProgress = ((Length - GetRemainingTimeWithoutOffset()) / Length).Clamp(0, 1);
            // 单步超过每帧上限时一步也走不了，之后差距只会越来越大，所以单步不能超过上限
            SlideAutoplay.Advance(ref DJAutoplayProgress, currentProgress, DJAutoplayRatio,
                _positionAtProgress ??= GetPositionFromProgress, SimulateContact);
        }

#if GODOT
        /// <summary>Applies the original slide skin to the converted bar and star slots.</summary>
        protected virtual void LoadSkin()
#else
        protected override void LoadSkin()
#endif
        {
            var barRenderers = SlideBarRenderers;
            var skin = MajInstances.SkinManager.GetSlideSkin();
#if !GODOT
            var star = Stars.Span[0]!;
#endif
            var barSprite = skin.Normal;
            var starSprite = skin.Star.Normal;
            Material? breakMaterial = null;

            if (IsMine)
            {
                barSprite = skin.Mine;
                starSprite = skin.Star.Mine;
                if (IsBreak)
                {
                    barSprite = skin.BreakMine;
                    starSprite = skin.Star.BreakMine;
                    breakMaterial = BreakMaterial;
                }
            }
            else
            {
                if (IsEach)
                {
                    barSprite = skin.Each;
                    starSprite = skin.Star.Each;
                }
                if (IsBreak)
                {
                    barSprite = skin.Break;
                    starSprite = skin.Star.Break;
                    breakMaterial = BreakMaterial;
                }
            }

            foreach (var renderer in barRenderers)
            {
                renderer.color = new Color(1f, 1f, 1f, 0f);
#if !GODOT
                NoteHelper.Sorting.Apply(renderer, NoteHelper.Sorting.NoteLayer.Slides, SortOrder--);
#endif

                renderer.sprite = barSprite;
            }

#if GODOT
            var starRenderer = Presentation.Star;
#else
            var starRenderer = star.GetComponent<SpriteRenderer>();
            NoteHelper.Sorting.Apply(starRenderer, NoteHelper.Sorting.NoteLayer.SlideStars);
#endif
            starRenderer.sprite = starSprite;
            if (breakMaterial is not null)
            {
                starRenderer.sharedMaterial = breakMaterial;
            }

            if (IsJustR)
            {
                SlideOK!.SetR();
            }
            else
            {
                SlideOK!.SetL();
            }
        }

#if !GODOT
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected Vector3 GetPositionFromProgress(float progress)
        {
            progress = progress.Clamp(0, 1);
            if (progress == 1)
            {
                return StarPositions[StarPositions.Count - 1];
            }
            var indexProcess = (StarPositions.Count - 1) * progress;
            var index = (int)indexProcess;
            var pos = indexProcess - index;

            var a = StarPositions[index + 1];
            var b = StarPositions[index];
            var ba = a - b;
            var newPos = (ba * pos) + b;

            return newPos;
        }
#if GODOT
        /// <summary>Converts the interpolated source star rotation to the clockwise canvas angle.</summary>
        /// <param name="newRotation">Quaternion from the original star sampler.</param>
        protected void ApplyStarRotation(in Quaternion newRotation)
        {
            DisplayRotation = IsMirror ? newRotation * s_Z180Rotation : newRotation;
            Presentation.Star.CanvasAngle = -2f * MathF.Atan2(DisplayRotation.Z, DisplayRotation.W);
        }
#else
        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void ApplyStarRotation(in Quaternion newRotation)
        {
            var star = Stars.Span[0];
            var starTransform = StarTransforms.Span[0];
            if (star is null)
            {
                return;
            }

            if (IsMirror)
            {
                starTransform.rotation = newRotation * s_Z180Rotation;
            }
            else
            {
                starTransform.rotation = newRotation;
            }
        }
#endif
    }
}
