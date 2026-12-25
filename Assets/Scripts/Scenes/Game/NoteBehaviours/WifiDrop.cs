using MajdataPlay.Buffers;
using MajdataPlay.Collections;
using MajdataPlay.Diagnostics;
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Numerics;
using MajdataPlay.Scenes.Game.Notes.Slide;
using MajdataPlay.Scenes.Game.Notes.Slide.Utils;
using MajdataPlay.Scenes.Game.Utils;
using MajdataPlay.Settings;
using MajdataPlay.Utils;
using System;
using System.Linq;
using System.Runtime.CompilerServices;
#if GODOT
using Color = Godot.Color;
using Material = MajdataPlay.GodotPlayer.NoteMaterial;
using Vector3 = Godot.Vector3;
#else
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
using UnityEngine.Profiling;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Behaviours
{
#if GODOT
    internal sealed class WifiDrop : SlideBase
#else
    internal sealed class WifiDrop : SlideBase, IMajComponent
#endif
    {
        readonly Vector3[] _starEndPositions = new Vector3[3];

        Vector3[] _starStartPositions = new Vector3[3];

        WifiTable _wifiTable = SlideTables.GetWifiTable(1);

        /// <summary>Gets a lane of the wifi table, before the player passed any of its areas.</summary>
        /// <param name="index">The lane: 0 left, 1 centre, 2 right.</param>
        /// <returns>The whole lane.</returns>
        private protected override Memory<SlideArea> GetInitialJudgeQueue(int index)
        {
            return index switch
            {
                0 => _wifiTable.Left,
                1 => _wifiTable.Center,
                2 => _wifiTable.Right,
                _ => base.GetInitialJudgeQueue(index)
            };
        }
        /// <summary>Gets the name the slide inspector shows for a lane.</summary>
        /// <param name="index">The lane: 0 left, 1 centre, 2 right.</param>
        /// <returns>The lane name.</returns>
        private protected override string GetJudgeQueueName(int index)
        {
            return index switch
            {
                0 => "Left",
                1 => "Center",
                2 => "Right",
                _ => base.GetJudgeQueueName(index)
            };
        }
        /// <summary>Gets the name and the judgment constant of the wifi table, which has one constant for both modes.</summary>
        /// <returns>The table name and its constant twice.</returns>
        private protected override (string Name, float Const, float ClassicConst) GetJudgeTableInfo()
        {
            return (_wifiTable.Name ?? string.Empty, _wifiTable.Const, _wifiTable.Const);
        }
        /// <summary>Gets where the three stars are once they have moved a share of their paths, as the star movement places them.</summary>
        /// <param name="progress">How far along the paths, from 0 to 1.</param>
        /// <returns>The positions of the right, centre and left stars.</returns>
        private protected override Vector3[] GetStarPositionsAt(float progress)
        {
            var positions = new Vector3[_starEndPositions.Length];
            for (var i = 0; i < positions.Length; i++)
            {
#if GODOT
                positions[i] = _starStartPositions[i].Lerp(_starEndPositions[i], progress);
#else
                positions[i] = Vector3.Lerp(_starStartPositions[i], _starEndPositions[i], progress);
#endif
            }
            return positions;
        }

#if GODOT
        /// <summary>Reads one rendered fan branch from the original start and end positions.</summary>
        /// <param name="index">Right, center or left branch index.</param>
        /// <param name="progress">The current movement fraction.</param>
        /// <returns>The original position on the note plane.</returns>
        internal Vector3 GetPosition(int index, float progress)
        {
            return _starStartPositions[index].Lerp(_starEndPositions[index], progress);
        }

        /// <summary>Gets the rotation of this Wi-Fi path on the Godot canvas.</summary>
        internal float CanvasAngle => (StartPos - 1) * Godot.Mathf.Pi / 4;

        /// <summary>Runs the source initialization after the converted child slots are attached.</summary>
        /// <param name="positions">Resolved local coordinates in prefab child order.</param>
        /// <param name="transforms">Signed scale and canvas rotation of each child.</param>
        internal void Prepare(Godot.Vector2[] positions, Godot.Vector3[] transforms)
        {
            for (var i = 0; i < positions.Length; i++)
            {
                var point = positions[i];
                var pose = transforms[i];
                SlideBarRenderers.Add(new GodotPlayer.NoteSprite
                {
                    localPosition = new Vector3(point.X, point.Y, 0f),
                    localScale = new Vector3(pose.X, pose.Y, 1f),
                    CanvasAngle = pose.Z
                });
            }
#else
        protected override void Awake()
        {
            base.Awake();
#endif
            EndPos = 5;
#if !GODOT
            var stars = Stars.Span;
            var starTransforms = StarTransforms.Span;
            var starRenderers = StarRenderers.Span;

            var slideParent = NoteManager.transform.GetChild(3);
            var centerStar = Instantiate(SlideStarPrefab, slideParent);
            var leftStar = Instantiate(SlideStarPrefab, slideParent);
            var rightStar = Instantiate(SlideStarPrefab, slideParent);

#endif
            var sensorPos = (SensorArea)(EndPos - 1);
            var rIndex = sensorPos.Diff(-1).GetIndex();
            var lIndex = sensorPos.Diff(1).GetIndex();

#if !GODOT
            rightStar.SetActive(true);
            centerStar.SetActive(true);
            leftStar.SetActive(true);
            stars[0] = rightStar;
            stars[1] = centerStar;
            stars[2] = leftStar;
            starRenderers[0] = stars[0]!.GetComponent<SpriteRenderer>();
            starRenderers[1] = stars[1]!.GetComponent<SpriteRenderer>();
            starRenderers[2] = stars[2]!.GetComponent<SpriteRenderer>();
#endif
            JudgeQueues[0] = _wifiTable.Left;
            JudgeQueues[1] = _wifiTable.Center;
            JudgeQueues[2] = _wifiTable.Right;
            _starEndPositions[0] = NoteHelper.GetTapPosition(rIndex, 4.8f);// R
            _starEndPositions[1] = NoteHelper.GetTapPosition(EndPos, 4.8f);// Center
            _starEndPositions[2] = NoteHelper.GetTapPosition(lIndex, 4.8f); // L

            if (IsClassic)
            {
                _starStartPositions[0] = NoteHelper.GetTapPosition(StartPos + 0.11f, 4.55f);
                _starStartPositions[1] = NoteHelper.GetTapPosition(StartPos, 4.8f);
                _starStartPositions[2] = NoteHelper.GetTapPosition(StartPos - 0.13f, 4.55f);
            }
            else
            {
                _starStartPositions[0] = NoteHelper.GetTapPosition(StartPos, 4.8f);
                _starStartPositions[1] = NoteHelper.GetTapPosition(StartPos, 4.8f);
                _starStartPositions[2] = NoteHelper.GetTapPosition(StartPos, 4.8f);
            }

#if !GODOT
            var slideOK = transform.GetChild(transform.childCount - 1).gameObject; //slideok is the last one
            slideOK.SetActive(true);
            SlideOK = slideOK.GetComponent<SlideOK>();
#endif
            SlideOK!.IsClassic = IsClassic;
            SlideOK.Shape = NoteHelper.GetSlideOKShapeFromSlideType("wifi");

#if !GODOT
            //Transform.rotation = Quaternion.Euler(0f, 0f, -45f * (StartPos - 1));

            for (var i = 0; i < Transform.childCount - 1; i++)
            {
                SlideBars.Add(Transform.GetChild(i).gameObject);
                SlideBarTransforms.Add(SlideBars[i].transform);
                SlideBarRenderers.Add(SlideBars[i].GetComponent<SpriteRenderer>());
            }

#endif
            SetActive(false);
            SetStarActive(false);
            SetSlideBarAlpha(0f);

#if !GODOT
            for (var i = 0; i < Stars.Length; i++)
            {
                var star = stars[i];
                if (star is null)
                {
                    continue;
                }
                starTransforms[i] = star.transform;
                NoteHelper.Sorting.SetPosition(star.transform, _starStartPositions[i]);
                star.transform.localScale = new Vector3(0f, 0f, 1f);
            }
#endif
            SlideLength = 20;
        }
        public override void Init()
        {
            if (State >= NoteStatus.Inited)
            {
                return;
            }
            
            _wifiTable.Dispose();
            _wifiTable = SlideTables.GetWifiTable(StartPos);
            var wifiConst = _wifiTable.Const;
            JudgeQueueLength = 4;

            JudgeQueues[0] = _wifiTable.Left;
            JudgeQueues[1] = _wifiTable.Center;
            JudgeQueues[2] = _wifiTable.Right;

            JudgeTiming = StartTiming + Length * (1 - wifiConst);
            LastWaitTimeSec = Length * wifiConst;

            // 计算Slide淡入时机
            // 在8.0速时应当提前300ms显示Slide
            FadeInTiming = -3.926913f / Speed;
            var fadeInOffset = 0f;
            if (UserSettings.Judge.OffsetUnit == OffsetUnitOption.Second)
            {
                fadeInOffset = UserSettings.Game.SlideFadeInOffset;
            }
            else
            {
                fadeInOffset = UserSettings.Game.SlideFadeInOffset * MajEnv.FRAME_LENGTH_SEC;
            }
            FadeInMaxAlpha = 1f;
            FadeInTiming += fadeInOffset;
            FadeInTiming += Timing;
            FadeInCompletedTiming = Timing - 0.05f;
            // Slide完全淡入时机
            // 正常情况下应为负值；速度过高将忽略淡入
            FadeInDurationTimeSec = (FadeInCompletedTiming - FadeInTiming).Clamp(0, 0.2f);
            FadeInCutoffTiming = FadeInTiming + FadeInDurationTimeSec;
            //淡入时机与正解帧间隔小于200ms时，加快淡入动画的播放速度
            //fadeInAnimator.speed = 0.2f / interval;
            //fadeInAnimator.SetTrigger("wifi");
            var sensorPos = (SensorArea)(EndPos - 1);
            var rIndex = sensorPos.Diff(-1).GetIndex();
            var lIndex = sensorPos.Diff(1).GetIndex();
            _starEndPositions[0] = NoteHelper.GetTapPosition(rIndex, 4.8f);// R
            _starEndPositions[1] = NoteHelper.GetTapPosition(EndPos, 4.8f);// Center
            _starEndPositions[2] = NoteHelper.GetTapPosition(lIndex, 4.8f); // L

            if (IsClassic)
            {
                _starStartPositions[0] = NoteHelper.GetTapPosition(StartPos + 0.11f, 4.55f);
                _starStartPositions[1] = NoteHelper.GetTapPosition(StartPos, 4.8f);
                _starStartPositions[2] = NoteHelper.GetTapPosition(StartPos - 0.13f, 4.55f);
            }
            else
            {
                _starStartPositions[0] = NoteHelper.GetTapPosition(StartPos, 4.8f);
                _starStartPositions[1] = NoteHelper.GetTapPosition(StartPos, 4.8f);
                _starStartPositions[2] = NoteHelper.GetTapPosition(StartPos, 4.8f);
            }

#if GODOT
            var pose = View.WifiResult;
            var rotation = CanvasAngle;
            foreach (var bar in SlideBarRenderers)
            {
                bar.localPosition = bar.localPosition.Rotated(Vector3.Back, -rotation);
                bar.CanvasAngle += rotation;
            }
            SlideOK!.Position = new Godot.Vector2(pose.X, -pose.Y).Rotated(rotation);
            SlideOK.Angle = rotation - Godot.Mathf.DegToRad(pose.Z);
            LoadSkin();
#else
            Transform.rotation = Quaternion.Euler(0f, 0f, -45f * (StartPos - 1));

            LoadSkin();
            SlideOK!.transform.SetParent(transform.parent);
            var stars = Stars.Span;
            var starTransforms = StarTransforms.Span;
            for (var i = 0; i < stars.Length; i++)
            {
                var star = stars[i];
                if (star is null)
                {
                    continue;
                }
                starTransforms[i] = star.transform;
                NoteHelper.Sorting.SetPosition(star.transform, _starStartPositions[i]);
                star.transform.localScale = new Vector3(0f, 0f, 1f);
            }

#endif
            if(!USERSETTING_SLIDE_SKIPPING)
            {
                for (var i = 0; i < JudgeQueues.Length; i++)
                {
                    var queueMemory = JudgeQueues[i];
                    var queue = queueMemory.Span;
                    for (var j = 0; j < queue.Length; j++)
                    {
                        ref var area = ref queue[j];
                        area.IsSkippable = false;
                    }
                }
            }

            State = NoteStatus.Inited;
        }
        protected override SensorCheckResult SensorCheck()
        {
            var result = base.SensorCheck();
            if (result.IsAnyAreaTriggered)
            {
                HideBar(GetIndex());
                PlaySFX();
            }
            return result;
        }

        void SlideCheck()
        {
            var thisFrameSec = ThisFrameSec;
            var startTiming = thisFrameSec - Timing;
            var tooLateTiming = StartTiming + Length + SLIDE_JUDGE_GOOD_AREA_MSEC / 1000 + MathF.Min(USERSETTING_JUDGE_OFFSET_SEC, 0);
            var isTooLate = thisFrameSec - tooLateTiming > 0;

            if (startTiming >= -0.05f)
            {
                IsCheckable = true;
            }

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
        int GetIndex()
        {
            if (JudgeQueues.IsEmpty())
            {
                return int.MaxValue;
            }
            else if (IsClassic)
            {
                var isRemainingOne = JudgeQueues.All(x => x.Length <= 1);
                if (isRemainingOne)
                {
                    return 8;
                }
            }
            else if (JudgeQueues[1].IsEmpty)
            {
                if (JudgeQueues[0].Length <= 1 && JudgeQueues[2].Length <= 1)
                {
                    return 9;
                }
            }
            var maxRemaing = 0;
            var index2Hide = int.MaxValue;
            for (var i = 0; i < JudgeQueues.Length; i++)
            {
                var queue = JudgeQueues[i];
                if(queue.Length > maxRemaing)
                {
                    maxRemaing = queue.Length;
                    index2Hide = queue.Span[0].ArrowProgressWhenFinished;
                }
            }

            return index2Hide;
        }
#if GODOT
        /// <inheritdoc/>
        internal override void OnPreUpdate()
#else
        [OnPreUpdate]
        internal void OnPreUpdate()
#endif
        {
#if !GODOT
            using (UnityProfiler.Create("WifiDrop.OnPreUpdate"))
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
            using (UnityProfiler.Create("WifiDrop.OnUpdate"))
#endif
            {
                AutoplayUpdate();
                SensorCheck();
                MineCheck();

#if !GODOT
                var stars = Stars.Span;
                var starTransforms = StarTransforms.Span;
                var starRenderers = StarRenderers.Span;
#endif
                switch (State)
                {
                    case NoteStatus.Inited:
#if !GODOT
                        SetStarActive(false);
#endif
                        if (ThisFrameSec - Timing > 0)
                        {
#if !GODOT
                            SetStarActive(true);
                            for (var i = 0; i < stars.Length; i++)
                            {
                                var starTransform = starTransforms[i];

                                NoteHelper.Sorting.SetPosition(starTransform, _starStartPositions[i]);
                            }
#endif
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
                            for (var i = 0; i < stars.Length; i++)
                            {
                                var starTransform = starTransforms[i];

                                starRenderers[i].color = new Color(1, 1, 1, 1);
                                if (!IsSlideNoHead)
                                {
                                    starTransform.localScale = new Vector3(1.5f, 1.5f, 1.5f);
                                }
                            }
#endif
                            State = NoteStatus.Running;
                            goto case NoteStatus.Running;
                        }
                        else if (IsSlideNoHead)
                        {
                            return;
                        }
                        var alpha = (1f - -timing / (StartTiming - Timing)).Clamp(0, 1);

#if GODOT
                        Presentation.ShowStar(alpha, IsClassic ? 1f + alpha / 2 : alpha + 0.5f);
#else
                        for (var i = 0; i < stars.Length; i++)
                        {
                            var starTransform = starTransforms[i];

                            starRenderers[i].color = new Color(1, 1, 1, alpha);
                            if (IsClassic)
                            {
                                var scale = 1 + alpha / 2;
                                starTransform.localScale = new Vector3(scale, scale, scale);
                            }
                            else
                            {
                                starTransform.localScale = new Vector3(alpha + 0.5f, alpha + 0.5f, alpha + 0.5f);
                            }
                        }
#endif
                        break;
                    case NoteStatus.Running:
                        var remaingTimeWithoutOffset = GetRemainingTimeWithoutOffset();
                        if (remaingTimeWithoutOffset == 0)
                        {
#if GODOT
                            Presentation.Progress = 1;
#else
                            for (var i = 0; i < stars.Length; i++)
                            {
                                var starTransform = starTransforms[i];
                                NoteHelper.Sorting.SetPosition(starTransform, _starEndPositions[i]);
                            }
#endif
                            State = NoteStatus.Arrived;
                            goto case NoteStatus.Arrived;
                        }
                        var process = (Length - remaingTimeWithoutOffset) / Length;

#if GODOT
                        Presentation.Progress = process;
#else
                        for (var i = 0; i < stars.Length; i++)
                        {
                            var starTransform = starTransforms[i];
                            var a = _starStartPositions[i];
                            var b = _starEndPositions[i];
                            var newPos = Vector3.Lerp(a, b, process);

                            NoteHelper.Sorting.SetPosition(starTransform, newPos); //TODO add some runhua
                        }
#endif
                        break;
                    case NoteStatus.Arrived:
                        break;
                }
            }
        }
        void AutoplayUpdate()
        {
            if (!IsAutoplay)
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
                case AutoplayModeOption.DJAuto_ButtonRing_First:
                case AutoplayModeOption.DJAuto_TouchPanel_First:
                    DJAutoplay();
                    break;
            }
        }
        protected override void Autoplay()
        {
            var process = ((Length - GetRemainingTimeWithoutOffset()) / Length).Clamp(0, 1);
            var queues = JudgeQueues.AsSpan();
            if (QueueRemaining == 0)
            {
                return;
            }
            else if (process >= 1)
            {
                AutoplayProgress = 1;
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
            else if (process > 0)
            {
                PlaySFX();
            }
            AutoplayProgress = process;
            var areaIndex = (int)(process * JudgeQueueLength) - 1;
            if (areaIndex < 0)
            {
                return;
            }
            var lastAreaIndex = AutoplayLastAreaIndex;
            if (lastAreaIndex != areaIndex)
            {
                AutoplayLastAreaIndex = areaIndex;
                var remaining = JudgeQueueLength - areaIndex;
                for(var i = 0; i < queues.Length; i++)
                {
                    ref var queueMemory = ref queues[i];
                    var indexDelta = queueMemory.Length - remaining;
                    if (indexDelta > 0)
                    {
                        queueMemory = queueMemory.Slice(indexDelta);
                    }
                }                
            }
            if(process > 0.7)
            {
                HideBar(9);
            }
            else if (process > 0.4)
            {
                HideBar(5);
            }
            else if (process > 0.15)
            {
                HideBar(2);
            }
        }
        void DJAutoplay()
        {
            BeginDJAutoTouchRecord();
            if (IsFinished)
            {
                return;
            }
            var currentProgress = ((Length - GetRemainingTimeWithoutOffset()) / Length).Clamp(0, 1);
            var startPos = NoteHelper.GetTapPosition(StartPos, 4.8f);
            SlideAutoplay.AdvanceWifi(ref DJAutoplayProgress, currentProgress, startPos, _starEndPositions, SimulateContact);
        }

#if GODOT
        /// <summary>Applies the original Wi-Fi skin to its bars and three guide stars.</summary>
        private void LoadSkin()
#else
        protected override void LoadSkin()
#endif
        {
            var barRenderers = SlideBarRenderers;
            var skin = MajInstances.SkinManager.GetWifiSkin();
#if !GODOT
            var starRenderers = StarRenderers.Span;
#endif
            var barSprites = skin.Normal;
            var starSprite = skin.Star.Normal;
            Material? breakMaterial = null;

            if (IsMine)
            {
                barSprites = skin.Mine;
                starSprite = skin.Star.Mine;
                if (IsBreak)
                {
                    barSprites = skin.BreakMine;
                    starSprite = skin.Star.BreakMine;
                    breakMaterial = BreakMaterial;
                }
            }
            else
            {
                if (IsEach)
                {
                    barSprites = skin.Each;
                    starSprite = skin.Star.Each;
                }
                if (IsBreak)
                {
                    barSprites = skin.Break;
                    starSprite = skin.Star.Break;
                    breakMaterial = BreakMaterial;
                }
            }
            foreach (var (i, renderer) in barRenderers.WithIndex())
            {
                renderer.color = new Color(1f, 1f, 1f, 0f);
#if !GODOT
                NoteHelper.Sorting.Apply(renderer, NoteHelper.Sorting.NoteLayer.Slides, SortOrder--);
#endif

                renderer.sprite = barSprites[i];
            }
#if GODOT
            Presentation.Star.sprite = starSprite;
            Presentation.Star.sharedMaterial = breakMaterial;
#else
            foreach (var (i, star) in Stars.Span.WithIndex())
            {
                var starRenderer = starRenderers[i];
                var starSortOrder = IsClassic && i != 1 ? -1 : 0;
                NoteHelper.Sorting.Apply(starRenderer, NoteHelper.Sorting.NoteLayer.SlideStars, starSortOrder);
                starRenderer.sprite = starSprite;
                if (breakMaterial is not null)
                {
                    starRenderer.sharedMaterial = breakMaterial;
                }
                star!.transform.rotation = Quaternion.Euler(0, 0, -22.5f * (8 + i + 2 * (StartPos - 1)));
            }


#endif
            if (IsJustR)
            {
                SlideOK!.SetR();
            }
            else
            {
                SlideOK!.SetL();
#if GODOT
                SlideOK.Angle += Godot.Mathf.Pi;
#else
                SlideOK!.transform.Rotate(new Vector3(0f, 0f, 180f));
#endif
            }
        }
#if GODOT
        /// <inheritdoc/>
        public override void Dispose()
#else
        void OnDestroy()
#endif
        {
            _wifiTable.Dispose();
        }
    }
}