using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
#if !GODOT
using MajdataPlay.Editor;
#endif
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Numerics;
using MajdataPlay.Rendering;
using MajdataPlay.Scenes.Game.Buffers;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Scenes.Game.Notes.Touch;
using MajdataPlay.Scenes.Game.Utils;
using MajdataPlay.Settings;
using MajdataPlay.Utils;
using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
#if GODOT
using Color = Godot.Color;
using Material = MajdataPlay.GodotPlayer.NoteMaterial;
using Mathf = Godot.Mathf;
using NoteSprite = MajdataPlay.GodotPlayer.NoteSprite;
using Sprite = Godot.Texture2D;
using Vector3 = Godot.Vector3;
#else
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.UI;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Behaviours
{
#if GODOT
    internal sealed class TouchHoldDrop : NoteLongDrop, INoteQueueMember<TouchQueueInfo>, IPoolableNote<TouchHoldPoolingInfo, TouchQueueInfo>
#else
    internal sealed class TouchHoldDrop : NoteLongDrop, INoteQueueMember<TouchQueueInfo>, IPoolableNote<TouchHoldPoolingInfo, TouchQueueInfo>, IMajComponent
#endif
    {
        public TouchGroup? GroupInfo { get; private set; } = null;
        public TouchHoldGroup? BodyGroupInfo { get; private set; } = null;
        public TouchQueueInfo QueueInfo { get; private set; } = TouchQueueInfo.Default;

        public char areaPosition;
        public bool isFirework;

#if GODOT
        /// <summary>Maps the source touch point to the corresponding canvas sprite.</summary>
        private NoteSprite _pointRenderer => View.Body;

        /// <summary>Maps the source touch border to the corresponding canvas sprite.</summary>
        private NoteSprite _borderRenderer => View.End;

        /// <summary>Maps the source touch transform to the corresponding canvas sprite.</summary>
        private NoteSprite Transform => View.Body;

        /// <summary>Gets the per-sensor outlines for the active chart.</summary>
        private MultTouchHandler _multTouchHandler => View.TouchHandler;

        /// <summary>Gets the four independently colored source sprite renderers.</summary>
        private NoteSprite[] _fanRenderers => View.Fans;

        /// <summary>Gets the local fan positions in the original child order.</summary>
        private NoteSprite[] _fanTransforms => View.Fans;

        /// <summary>Normal progress texture chosen at initialization.</summary>
        private Sprite? board_On;

        /// <summary>Progress texture for a released hold.</summary>
        private Sprite? board_Off;
#else
        Sprite board_On;
        Sprite board_Off;

        readonly GameObject[] _fans = new GameObject[4];
        readonly Transform[] _fanTransforms = new Transform[4];
        readonly SpriteRenderer[] _fanRenderers = new SpriteRenderer[4];

#endif
        ButtonZone? _buttonPos;

        float displayDuration;
        float moveDuration;
        float wholeDuration;

#if !GODOT
        GameObject _pointObject;
        GameObject _borderObject;
        SpriteRenderer _pointRenderer;
        RawSpriteRenderer _borderRenderer;
        NotePoolManager _notePoolManager;
        MultTouchHandler _multTouchHandler;
        private MaterialPropertyBlock _borderMpb;
#endif

        int _lastHoldState = HOLD_STATE_NONE;
        int _lastHeadState = HOLD_HEAD_STATE_NOT_JUDGED;

#if !GODOT
        [ReadOnlyField]
        [SerializeField]
#endif
        float _waitReleaseTimeSec = 0;

        Range<float> _bodyCheckRange;
        //readonly float _touchPanelOffset = MajEnv.UserSetting?.Judge.TouchPanelOffset ?? 0;

        const int _fanSpriteSortOrder = 2;
        const int _borderSortOrder = 6;
        const int _pointBorderSortOrder = 1;

#if GODOT
        /// <summary>Determines the border sprite from the source body state.</summary>
        internal bool Released => _lastHoldState == HOLD_STATE_RELEASED;

        /// <summary>Uses the stable slot allocated by the active Godot note pool.</summary>
        private int InstanceID => View.InstanceId;
#else
        private static readonly int s_ProgressPropertyId = Shader.PropertyToID("_Progress");

        protected override void Awake()
        {
            base.Awake();
            _notePoolManager = Majdata<NotePoolManager>.Instance!;
            _multTouchHandler = Majdata<MultTouchHandler>.Instance!;

            _fanTransforms[0] = Transform.GetChild(4);
            _fanTransforms[1] = Transform.GetChild(3);
            _fanTransforms[2] = Transform.GetChild(2);
            _fanTransforms[3] = Transform.GetChild(1);

            _fans[0] = _fanTransforms[0].gameObject;
            _fans[1] = _fanTransforms[1].gameObject;
            _fans[2] = _fanTransforms[2].gameObject;
            _fans[3] = _fanTransforms[3].gameObject;

            for (var i = 0; i < 4; i++)
            {
                _fanRenderers[i] = _fans[i].GetComponent<SpriteRenderer>();
            }

            _pointObject = transform.GetChild(5).gameObject;
            _borderObject = transform.GetChild(0).gameObject;
            _pointRenderer = _pointObject.GetComponent<SpriteRenderer>();
            _borderRenderer = _borderObject.GetComponent<RawSpriteRenderer>();
            _borderMpb = new();

            _pointObject.SetActive(true);
            _borderObject.SetActive(true);

#if GODOT
            Transform.localPosition = Vector3.zero;
#else
            NoteHelper.Sorting.SetPosition(Transform, Vector3.zero);
#endif
            SetFansColor(new Color(1f, 1f, 1f, 0f));
            SetFansPosition(TouchFanStartDistance);

            SetActiveWithRenderer(false);

            for (var i = 0; i < _fanRenderers.Length; i++)
            {
                var renderer = _fanRenderers[i];
                renderer.enabled = false;
            }
            _borderRenderer.enabled = false;

            var scale = Transform.localScale;
            Transform.localScale = new Vector3(scale.x * USERSETTING_TOUCH_SCALE, scale.y * USERSETTING_TOUCH_SCALE, 1f);
        }
#endif
        public void Init(TouchHoldPoolingInfo poolingInfo)
        {
            if (State >= NoteStatus.Inited && State < NoteStatus.End)
            {
                return;
            }

            StartPos = poolingInfo.StartPos;
            areaPosition = poolingInfo.AreaPos;
            Timing = poolingInfo.Timing - TOUCH_HOLD_DISPLAY_OFFSET_SEC;
            JudgeTiming = poolingInfo.Timing;
            SortOrder = poolingInfo.NoteSortOrder;
            Speed = poolingInfo.Speed;
            IsEach = poolingInfo.IsEach;
            IsBreak = poolingInfo.IsBreak;
            IsEX = poolingInfo.IsEX;
            IsMine = poolingInfo.IsMine;
            QueueInfo = poolingInfo.QueueInfo;
            GroupInfo = poolingInfo.GroupInfo;
            BodyGroupInfo = poolingInfo.TouchHoldGroupInfo;
            IsJudged = false;
            _lastHoldState = HOLD_STATE_NONE;
            _lastHeadState = HOLD_HEAD_STATE_NOT_JUDGED;
            Length = poolingInfo.LastFor;
            isFirework = poolingInfo.IsFirework;
            SensorPos = poolingInfo.SensorPos;
            JudgeResult = JudgeGrade.Miss;
            if (SensorPos < SensorArea.B1 && SensorPos >= SensorArea.A1)
            {
                _buttonPos = SensorPos.ToButtonZone();
            }
            else
            {
                _buttonPos = null;
            }
            PlayerReleaseTimeSec = 0;
            JudgableRange = new(JudgeTimingWithOffset - (TOUCH_JUDGE_SEG_1ST_PERFECT_MSEC / 1000f),
                JudgeTimingWithOffset + (TOUCH_JUDGE_GOOD_AREA_MSEC / 1000f),
                ContainsType.Closed);
            _waitReleaseTimeSec = 0;

            if (Length <= TOUCH_HOLD_HEAD_IGNORE_LENGTH_SEC + TOUCH_HOLD_TAIL_IGNORE_LENGTH_SEC)
            {
                _bodyCheckRange = DEFAULT_HOLD_BODY_CHECK_RANGE;
            }
            else
            {
                _bodyCheckRange = new Range<float>(Timing + TOUCH_HOLD_HEAD_IGNORE_LENGTH_SEC, Timing + Length - TOUCH_HOLD_TAIL_IGNORE_LENGTH_SEC, ContainsType.Closed);
            }

            wholeDuration = NoteLoader.GetTouchDuration(Speed);
            moveDuration = 0.8f * wholeDuration;
            displayDuration = 0.2f * wholeDuration;

#if GODOT
            View.ResetRenderers();
            Transform.localScale = new Vector3(USERSETTING_TOUCH_SCALE, USERSETTING_TOUCH_SCALE, 1f);
            SetFanActive(false);
#endif
            LoadSkin();

            SetBorderProgress(0f);
            SetFansColor(new Color(1f, 1f, 1f, 0f));
#if !GODOT
            SetActiveWithoutRenderer(true);
#endif

#if GODOT
            Transform.localPosition = NoteHelper.GetTouchAreaPosition(SensorPos);
#else
            NoteHelper.Sorting.SetPosition(Transform, NoteHelper.GetTouchAreaPosition(SensorPos));
#endif
            SetFansPosition(TouchFanStartDistance);

            for (var i = 0; i < 4; i++)
            {
                NoteHelper.Sorting.Apply(_fanRenderers[i], NoteHelper.Sorting.NoteLayer.Touch, SortOrder - (_fanSpriteSortOrder + i));
            }
            NoteHelper.Sorting.Apply(_pointRenderer, NoteHelper.Sorting.NoteLayer.Touch, SortOrder - _pointBorderSortOrder);
#if GODOT
            NoteHelper.Sorting.Apply(_borderRenderer, NoteHelper.Sorting.NoteLayer.TouchHoldBorder, SortOrder - _borderSortOrder);
#else
            _borderRenderer.SortingLayerName = "Default";
            _borderRenderer.SortingOrder = 0;
            NoteHelper.Sorting.SetLocalZPosition(_borderObject.transform, NoteHelper.Sorting.GetZIndex(NoteHelper.Sorting.NoteLayer.TouchHoldBorder, SortOrder - _borderSortOrder));

#endif
            State = NoteStatus.Inited;
        }
        private void End()
        {
            if (IsEnded)
            {
                return;
            }

            State = NoteStatus.End;
            _multTouchHandler.Unregister(SensorPos);
            BodyGroupInfo?.UnregisterTrigger(InstanceID);
            BodyGroupInfo?.Exit();
            if (!IsMine)
            {
                if (NoteJudgment.CountLastRelease(_lastHoldState, JudgeResult))
                {
                    PlayerReleaseTimeSec += MajTimeline.DeltaTime;
                }
                JudgeResult = HoldEndJudge(JudgeResult, TOUCH_HOLD_HEAD_IGNORE_LENGTH_SEC + TOUCH_HOLD_TAIL_IGNORE_LENGTH_SEC);
            }
            ConvertJudgeGrade(ref JudgeResult);
            var result = new NoteJudgeResult()
            {
                Grade = JudgeResult,
                IsBreak = IsBreak,
                IsMine = IsMine,
                IsEX = IsEX,
                Diff = JudgeDiff,
            };
#if !GODOT
            SetActive(false);
#endif
            ObjectCounter.ReportResult(this, result);
#if GODOT
            View.Complete(result);
#endif
            if (!IsJudged)
            {
                NoteManager.NextTouch(QueueInfo);
            }
            if (isFirework && !result.IsMissOrTooFast)
            {
#if GODOT
                EffectManager.PlayFireworkEffect(Transform.localPosition);
#else
                EffectManager.PlayFireworkEffect(transform.position);
#endif
            }

            PlayJudgeSFX(new NoteJudgeResult()
            {
                Grade = JudgeResult,
                IsBreak = false,
                IsEX = false,
                Diff = JudgeDiff,
                IsMine = IsMine
            });
            _lastHoldState = HOLD_STATE_NONE;
            _lastHeadState = HOLD_HEAD_STATE_NOT_JUDGED;
            AudioEffMana.StopTouchHoldSound();
#if !GODOT
            EffectManager.PlayTouchHoldJudgeResult(SensorPos, result);
#endif
            EffectManager.ResetHoldEffect(SensorPos);
#if !GODOT
            _notePoolManager.Collect(this);
#endif
        }

#if GODOT
        /// <summary>Resolves the source skin on the current Godot sprite slots.</summary>
        private void LoadSkin()
#else
        protected override void LoadSkin()
#endif
        {
            var skin = MajInstances.SkinManager.GetTouchHoldSkin();

            SetFansMaterial(DefaultMaterial);
            if(IsMine)
            {
                if (IsBreak)
                {
                    for (var i = 0; i < 4; i++)
                    {
                        _fanRenderers[i].sprite = skin.Fans_Break_Mine[i];
                    }
                    _pointRenderer.sprite = skin.Point_Break_Mine;
                    SetFansMaterial(BreakMaterial);
                }
                else
                {
                    for (var i = 0; i < 4; i++)
                    {
                        _fanRenderers[i].sprite = skin.Fans_Mine[i];
                    }
                    _pointRenderer.sprite = skin.Point_Mine;
                }
            }
            else
            {
                if (IsBreak)
                {
                    for (var i = 0; i < 4; i++)
                    {
                        _fanRenderers[i].sprite = skin.Fans_Break[i];
                    }
                    _pointRenderer.sprite = skin.Point_Break;
                    SetFansMaterial(BreakMaterial);
                }
                else
                {
                    for (var i = 0; i < 4; i++)
                    {
                        _fanRenderers[i].sprite = skin.Fans[i];
                    }
                    if (IsEach)
                    {
                        _pointRenderer.sprite = skin.Point_Each;
                    }
                    else
                    {
                        _pointRenderer.sprite = skin.Point;
                    }
                }
            }
            
            board_On = skin.GetBorder(IsBreak, IsMine);
#if GODOT
            _borderRenderer.sprite = board_On;
#else
            _borderRenderer.Sprite = board_On;
#endif
            board_Off = skin.Off;
        }
        protected override void Judge(float currentSec)
        {
            if (IsJudged)
            {
                return;
            }

            var diffSec = currentSec - JudgeTimingWithOffset;
            var isFast = diffSec < 0;
            JudgeDiff = diffSec * 1000;
            var diffMSec = MathF.Abs(diffSec * 1000);

            if (isFast && diffMSec > TOUCH_JUDGE_SEG_1ST_PERFECT_MSEC)
            {
                return;
            }

            var result = NoteJudgment.Touch(diffMSec);
            ConvertJudgeGrade(ref result);
            JudgeResult = result;
            IsJudged = true;
            BodyGroupInfo?.RegisterTrigger(InstanceID);
            _lastHeadState = HOLD_HEAD_STATE_JUDGED_AND_NOT_FEEDBACK;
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
            using (UnityProfiler.Create("TouchHoldDrop.OnPreUpdate"))
#endif
            {
                TooLateCheck();
                HeadCheck();
                ReportHoldInput(IsUseButtonRingForTouch ? _buttonPos : null);
                MineHeadCheck();
                MineBodyCheck();
                BodyCheck();
                ForceEndCheck();
                Autoplay();
            }
        }
#if !GODOT
        [OnUpdate]
#endif
        internal void OnUpdate()
        {
#if !GODOT
            using (UnityProfiler.Create("TouchHoldDrop.OnUpdate"))
#endif
            {
                var timing = GetTimeSpanToArriveTiming();

                switch (State)
                {
                    case NoteStatus.Inited:
                        if (-timing < wholeDuration)
                        {
                            _multTouchHandler.Register(SensorPos, IsEach, IsBreak);
                            SetPointActive(true);
                            SetFanActive(true);
                            State = NoteStatus.Scaling;
                            goto case NoteStatus.Scaling;
                        }
                        return;
                    case NoteStatus.Scaling:
                        {
#if GODOT
                            var newColor = Godot.Colors.White;
#else
                            var newColor = Color.white;
#endif
                            if (-timing < moveDuration)
                            {
#if GODOT
                                SetFansColor(Godot.Colors.White);
#else
                                SetFansColor(Color.white);
#endif
                                State = NoteStatus.Running;
                                goto case NoteStatus.Running;
                            }
                            var alpha = ((wholeDuration + timing) / displayDuration).Clamp(0, 1);
#if GODOT
                            newColor.A = alpha;
#else
                            newColor.a = alpha;
#endif
                            SetFansColor(newColor);
                        }
                        return;
                    case NoteStatus.Running:
                        {
                            var pow = -Mathf.Exp(8 * (timing * 0.43f / moveDuration) - 0.85f) + 0.42f;
                            var distance = Mathf.Clamp(pow * TouchFadeInRatio, 0f, TouchFanStartDistance);
                            if (float.IsNaN(distance))
                            {
                                distance = 0f;
                            }
                            if (timing >= 0)
                            {
                                var _pow = -Mathf.Exp(-0.85f) + 0.42f;
                                var _distance = Mathf.Clamp(_pow * TouchFadeInRatio, 0f, TouchFanStartDistance);
                                SetFansPosition(_distance);
                                SetBorderActive(true);
                                State = NoteStatus.Arrived;
                                goto case NoteStatus.Arrived;
                            }
                            else
                            {
                                SetFansPosition(distance);
                            }
                        }
                        return;
                    case NoteStatus.Arrived:
                        {
                            var value = (1 - ((Length - timing) / Length));
                            var progress = value.Clamp(0, 1f);
                            SetBorderProgress(progress);
                        }
                        return;
                }
            }
        }
        private void RegisterGrade()
        {
            GroupInfo?.RegisterHead(JudgeResult, JudgeDiff);
        }
        private void TooLateCheck()
        {
            // Too late check
            if (IsEnded || IsJudged)
            {
                return;
            }

            var timing = GetTimeSpanToJudgeTiming();
            var isTooLate = timing > TOUCH_JUDGE_GOOD_AREA_MSEC / 1000;

            if (!isTooLate)
            {
                if (GroupInfo is not null)
                {
                    if (GroupInfo.SharedGrade is JudgeGrade grade)
                    {
                        IsJudged = true;
                        JudgeResult = grade;
                        JudgeDiff = GroupInfo.JudgeDiff;
                        _lastHeadState = HOLD_HEAD_STATE_JUDGED_AND_NOT_FEEDBACK;
                        NoteManager.NextTouch(QueueInfo);
                        BodyGroupInfo?.RegisterTrigger(InstanceID);
                    }
                }
            }
            else
            {
                JudgeResult = JudgeGrade.Miss;
                IsJudged = true;
                JudgeDiff = TOUCH_JUDGE_GOOD_AREA_MSEC;
                _lastHeadState = HOLD_HEAD_STATE_JUDGED;
                NoteManager.NextTouch(QueueInfo);
            }
        }
        private void MineHeadCheck()
        {
            if (!IsMine || IsEnded || !IsInited || IsJudged)
            {
                return;
            }
            if (GetTimeSpanToJudgeTiming() > 0)
            {
                IsJudged = true;
                JudgeResult = JudgeGrade.Perfect;
                NoteManager.NextTouch(QueueInfo);
                EffectManager.PlayHoldEffect(SensorPos, JudgeResult);
                PlayHoldEffect();
                _lastHoldState = HOLD_STATE_PRESSED;
            }
        }
        private void HeadCheck()
        {
            if (IsEnded || !IsInited || IsJudged || AutoplayMode == AutoplayModeOption.Enable)
            {
                return;
            }
            else if (!JudgableRange.InRange(ThisFrameSec) || !NoteManager.IsCurrentNoteJudgeable(QueueInfo))
            {
                return;
            }

#if !(UNITY_ANDROID || UNITY_IOS || GODOT_ANDROID || GODOT_IOS)
            if (IsUseButtonRingForTouch && _buttonPos is { } button)
            {
                while (!IsJudged && NoteManager.TryUseButtonClickEvent(button, ThisFrameSec, out var buttonTime))
                {
                    Judge(buttonTime);
                }
            }
#endif
            while (!IsJudged && NoteManager.TryUseSensorClickEvent(SensorPos, ThisFrameSec, out var sensorTime))
            {
                Judge(sensorTime - USERSETTING_TOUCHPANEL_OFFSET_SEC);
            }
            if (IsJudged)
            {
                var isMineForceEnd = false;
                if (IsMine)
                {
                    if (JudgeResult >= JudgeGrade.Perfect)
                    {
                        JudgeResult = JudgeGrade.TooFast;
                        isMineForceEnd = true;
                    }
                    else
                    {
                        JudgeResult = JudgeGrade.Miss;
                        isMineForceEnd = true;
                    }
                }
                NoteManager.NextTouch(QueueInfo);
                EffectManager.PlayHoldEffect(SensorPos, JudgeResult);
                RegisterGrade();
                if (isMineForceEnd)
                {
                    End();
                }
            }
        }
        private void MineBodyCheck()
        {
            if (!IsMine)
            {
                return;
            }
            else if (!IsInited || IsEnded || !IsJudged)
            {
                return;
            }
            var on = NoteManager.CheckSensorStatusInThisFrame(SensorPos, SwitchStatus.On);

            if (on)
            {
                JudgeResult = JudgeGrade.Miss;
                End();
            }
        }
        private void BodyCheck()
        {
            if (IsMine)
            {
                return;
            }
            else if (!IsInited || IsEnded)
            {
                return;
            }
            if (_lastHeadState is HOLD_HEAD_STATE_JUDGED_AND_NOT_FEEDBACK || 
                (_lastHeadState is HOLD_HEAD_STATE_JUDGED && JudgeResult != JudgeGrade.Miss) ||
                _lastHoldState is HOLD_STATE_PRESSED)
            {
                AudioEffMana.PlayTouchHoldSound();
            }

            if (!_bodyCheckRange.InRange(ThisFrameSec) || !NoteController.IsStart)
            {
                if (_lastHeadState == HOLD_HEAD_STATE_JUDGED_AND_NOT_FEEDBACK && GetRemainingTime() < Length)
                {
                    EffectManager.PlayHoldEffect(SensorPos, JudgeResult);
                    _lastHeadState = HOLD_HEAD_STATE_JUDGED;
                }
                return;
            }
            var on = NoteManager.CheckSensorStatusInThisFrame(SensorPos, SwitchStatus.On);

            if (BodyGroupInfo is not null)
            {
                on = BodyGroupInfo.UpdateTrigger(InstanceID, on);
            }

            if (on || IsAutoplay)
            {
                PlayHoldEffect();
                _waitReleaseTimeSec = 0;
                _lastHoldState = HOLD_STATE_PRESSED;
            }
            else
            {
                var isNeverBeenReleased = _lastHoldState != HOLD_STATE_RELEASED;
                var isForgiving = _waitReleaseTimeSec <= DELUXE_HOLD_RELEASE_IGNORE_TIME_SEC;
                var isHeadJudged = _lastHeadState != HOLD_HEAD_STATE_NOT_JUDGED;
                if (isHeadJudged && isNeverBeenReleased && isForgiving)
                {
                    _waitReleaseTimeSec += MajTimeline.DeltaTime;
                    return;
                }
                else if (_waitReleaseTimeSec != 0)
                {
                    PlayerReleaseTimeSec += _waitReleaseTimeSec;
                    _waitReleaseTimeSec = 0;
                }
                PlayerReleaseTimeSec += MajTimeline.DeltaTime;
                StopHoldEffect();
                _lastHoldState = HOLD_STATE_RELEASED;
            }
        }
        private void ForceEndCheck()
        {
            if (!IsJudged || IsEnded)
            {
                return;
            }

            var remainingTime = GetRemainingTime();

            if (remainingTime == 0)
            {
                End();
            }
        }
#if !GODOT
        public override void SetActive(bool state)
        {
            if (Active == state)
            {
                return;
            }
            SetActiveWithRenderer(state);
        }
        private void SetActiveWithoutRenderer(bool state)
        {
            base.SetActive(state);
        }
        private void SetActiveWithRenderer(bool state)
        {
            base.SetActive(state);
            SetFanActive(state);
            SetBorderActive(state);
            SetPointActive(state);
        }
#endif
        private void SetFanActive(bool state)
        {
            for (var i = 0; i < _fanRenderers.Length; i++)
            {
                _fanRenderers[i].enabled = state;
            }
        }
        private void SetPointActive(bool state)
        {
            _pointRenderer.enabled = state;
        }
        private void SetBorderActive(bool state)
        {
            _borderRenderer.enabled = state;
        }

        private void SetFansPosition(in float distance)
        {
            for (var i = 0; i < 4; i++)
            {
                var pos = (0.226f + distance) * GetAngle(i);
#if !GODOT
                pos.z = _fanTransforms[i].localPosition.z;
#endif
                _fanTransforms[i].localPosition = pos;
            }
        }
        private void PlayHoldEffect()
        {
            //var r = MajInstances.AudioManager.GetSFX("touch_Hold_riser.wav");
            //MajDebug.Log($"IsPlaying:{r.IsPlaying}\nCurrent second: {r.CurrentSec}s");
            if (_lastHoldState != HOLD_STATE_PRESSED)
            {
                EffectManager.PlayHoldEffect(SensorPos, JudgeResult);
#if GODOT
                _borderRenderer.sprite = board_On;
#else
                _borderRenderer.Sprite = board_On;
#endif
                if (_lastHoldState < HOLD_STATE_RELEASED)
                {
                    SetFansMaterial(DefaultMaterial);
                }
            }
        }
        private void StopHoldEffect()
        {
            if (_lastHoldState != HOLD_STATE_RELEASED)
            {
                EffectManager.ResetHoldEffect(SensorPos);
#if GODOT
                _borderRenderer.sprite = board_Off;
#else
                _borderRenderer.Sprite = board_Off;
#endif
                if (_lastHoldState < HOLD_STATE_RELEASED)
                {
                    SetFansMaterial(DefaultMaterial);
                }
            }
        }
        private Vector3 GetAngle(int index)
        {
#if GODOT
            var angle = Mathf.Pi / 4 + index * (Mathf.Pi / 2);
#else
            var angle = Mathf.PI / 4 + index * (Mathf.PI / 2);
#endif
#if GODOT
            return new Vector3(Mathf.Sin(angle), Mathf.Cos(angle), 0f);
#else
            return new Vector3(Mathf.Sin(angle), Mathf.Cos(angle));
#endif
        }
        private void SetFansColor(Color color)
        {
            foreach (var fan in _fanRenderers.AsSpan())
                fan.color = color;
        }
        private void SetFansMaterial(Material material)
        {
            for (var i = 0; i < 4; i++)
            {
                _fanRenderers[i].sharedMaterial = material;
            }
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SetBorderProgress(float progress)
        {
#if GODOT
            View.Progress = progress;
#else
            _borderRenderer.GetPropertyBlock(_borderMpb);
            _borderMpb.SetFloat(s_ProgressPropertyId, progress);
            _borderRenderer.SetPropertyBlock(_borderMpb);
#endif
        }
        protected override void PlaySFX()
        {
            AudioEffMana.PlayTouchHoldSound();
        }
        protected override void PlayJudgeSFX(in NoteJudgeResult judgeResult)
        {
            AudioEffMana.PlayTapSound(judgeResult);
            if (isFirework)
            {
                //if user touched the mine we dont get firework
                if (judgeResult.IsMissOrTooFast)
                    return;
                AudioEffMana.PlayHanabiSound();
            }
        }

        #region Autoplay Implementation

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected override void Autoplay()
        {
            switch (AutoplayMode)
            {
                case AutoplayModeOption.Enable:
                    if (!IsAutoplay)
                    {
                        return;
                    }
                    else if (IsJudged)
                    {
                        if (GetRemainingTime() == 0)
                        {
                            End();
                        }
                        return;
                    }
                    if (GetTimeSpanToJudgeTiming() >= -0.016667f)
                    {
                        var autoplayGrade = AutoplayGrade;
                        if (((int)autoplayGrade).InRange(0, 14))
                        {
                            JudgeResult = autoplayGrade;
                        }
                        else
                        {
                            JudgeResult = (JudgeGrade)Randomizer.Next(0, 15);
                        }
                        ConvertJudgeGrade(ref JudgeResult);
                        IsJudged = true;
                        JudgeDiff = JudgeResult switch
                        {
                            < JudgeGrade.Perfect => 1,
                            > JudgeGrade.Perfect => -1,
                            _ => 0
                        };
                        PlayJudgeSFX(new NoteJudgeResult()
                        {
                            Grade = JudgeResult,
                            IsBreak = IsBreak,
                            IsEX = IsEX,
                            IsMine = IsMine,
                            Diff = JudgeDiff
                        });
                        _lastHeadState = HOLD_HEAD_STATE_JUDGED_AND_NOT_FEEDBACK;
                    }
                    break;
                case AutoplayModeOption.DJAuto_TouchPanel_First:
                case AutoplayModeOption.DJAuto_ButtonRing_First:
                    DJAutoplay();
                    break;
            }

        }
        private void DJAutoplay()
        {
            if (!IsAutoplay || IsEnded)
            {
                return;
            }
            else if (IsJudged)
            {
                NoteManager.SimulateSensorPress(SensorPos);
                return;
            }
            else if (!NoteManager.IsCurrentNoteJudgeable(QueueInfo))
            {
                return;
            }
            else if (GetTimeSpanToArriveTiming() < -FRAME_LENGTH_SEC)
            {
                return;
            }
            NoteManager.SimulateSensorClick(SensorPos);
        }

        #endregion
    }
}
