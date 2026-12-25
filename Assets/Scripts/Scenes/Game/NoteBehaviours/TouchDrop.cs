using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
using MajdataPlay.Extensions;
using MajdataPlay.IO;
using MajdataPlay.Numerics;
using MajdataPlay.Scenes.Game.Buffers;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Scenes.Game.Notes.Touch;
using MajdataPlay.Scenes.Game.Utils;
using MajdataPlay.Settings;
using MajdataPlay.Utils;
using System;
using System.Runtime.CompilerServices;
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
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Behaviours
{
#if GODOT
    internal sealed class TouchDrop : NoteDrop, IPoolableNote<TouchPoolingInfo, TouchQueueInfo>, INoteQueueMember<TouchQueueInfo>
#else
    internal sealed class TouchDrop : NoteDrop, IPoolableNote<TouchPoolingInfo, TouchQueueInfo>, INoteQueueMember<TouchQueueInfo>, IMajComponent
#endif
    {
        public TouchGroup? GroupInfo { get; set; }
        public TouchQueueInfo QueueInfo { get; set; } = TouchQueueInfo.Default;


        bool _isFirework = false;
        /// <summary>
        /// Undefined
        /// </summary>
        float _displayDuration;
        /// <summary>
        /// Touch淡入结束，开始移动
        /// </summary>
        float _moveDuration;
        /// <summary>
        /// Touch开始淡入的时刻
        /// </summary>
        float _wholeDuration;

#if GODOT
        /// <summary>Maps the source touch point to the corresponding canvas sprite.</summary>
        private NoteSprite _pointRenderer => View.Body;

        /// <summary>Maps the source touch border to the corresponding canvas sprite.</summary>
        private NoteSprite _justBorderRenderer => View.End;

        /// <summary>Maps the source touch transform to the corresponding canvas sprite.</summary>
        private NoteSprite Transform => View.Body;

        /// <summary>Gets the per-sensor outlines for the active chart.</summary>
        private MultTouchHandler _multTouchHandler => View.TouchHandler;

        /// <summary>Gets the four independently colored source sprite renderers.</summary>
        private NoteSprite[] _fanRenderers => View.Fans;

        /// <summary>Gets the local fan positions in the original child order.</summary>
        private NoteSprite[] _fanTransforms => View.Fans;
#else
        readonly SpriteRenderer[] _fanRenderers = new SpriteRenderer[4];
        readonly GameObject[] _fans = new GameObject[4];
        readonly Transform[] _fanTransforms = new Transform[4];
#endif

        ButtonZone? _buttonPos;

#if !GODOT
        GameObject _pointObject;
        GameObject _justBorderObject;

        SpriteRenderer _pointRenderer;
        SpriteRenderer _justBorderRenderer;

        MultTouchHandler _multTouchHandler;
        NotePoolManager _notePoolManager;

        //readonly float _touchPanelOffset = MajEnv.UserSetting?.Judge.TouchPanelOffset ?? 0;
#endif

        const int _fanSpriteSortOrder = 3;
        const int _justBorderSortOrder = 1;
        const int _pointBorderSortOrder = 2;

#if !GODOT
        protected override void Awake()
        {
            base.Awake();
            _notePoolManager = Majdata<NotePoolManager>.Instance!;
            _multTouchHandler = Majdata<MultTouchHandler>.Instance!;

            _fanTransforms[0] = Transform.GetChild(3);
            _fanTransforms[1] = Transform.GetChild(2);
            _fanTransforms[2] = Transform.GetChild(1);
            _fanTransforms[3] = Transform.GetChild(4);

            _fans[0] = _fanTransforms[0].gameObject;
            _fans[1] = _fanTransforms[1].gameObject;
            _fans[2] = _fanTransforms[2].gameObject;
            _fans[3] = _fanTransforms[3].gameObject;

            for (var i = 0; i < 4; i++)
            {
                _fanRenderers[i] = _fans[i].GetComponent<SpriteRenderer>();
            }

            _pointObject = Transform.GetChild(0).gameObject;
            _pointRenderer = _pointObject.GetComponent<SpriteRenderer>();

            _justBorderObject = Transform.GetChild(5).gameObject;
            _justBorderRenderer = _justBorderObject.GetComponent<SpriteRenderer>();

            _pointObject.SetActive(true);
            _justBorderObject.SetActive(true);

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

            var scale = Transform.localScale;
            Transform.localScale = new Vector3(scale.x * USERSETTING_TOUCH_SCALE, scale.y * USERSETTING_TOUCH_SCALE, 1f);
        }
#endif
        public void Init(TouchPoolingInfo poolingInfo)
        {
            if (State >= NoteStatus.Inited && State < NoteStatus.End)
            {
                return;
            }

            StartPos = poolingInfo.StartPos;
            Timing = poolingInfo.Timing - TOUCH_DISPLAY_OFFSET_SEC;
            JudgeTiming = poolingInfo.Timing;
            SortOrder = poolingInfo.NoteSortOrder;
            Speed = poolingInfo.Speed;
            IsEach = poolingInfo.IsEach;
            IsBreak = poolingInfo.IsBreak;
            IsEX = poolingInfo.IsEX;
            IsMine = poolingInfo.IsMine;
            QueueInfo = poolingInfo.QueueInfo;
            IsJudged = false;
            _isFirework = poolingInfo.IsFirework;
            GroupInfo = poolingInfo.GroupInfo;
            SensorPos = poolingInfo.SensorPos;
            if (SensorPos < SensorArea.B1 && SensorPos >= SensorArea.A1)
            {
                _buttonPos = SensorPos.ToButtonZone();
            }
            else
            {
                _buttonPos = null;
            }
            JudgableRange = new(JudgeTimingWithOffset - (TOUCH_JUDGE_SEG_1ST_PERFECT_MSEC / 1000f),
                JudgeTimingWithOffset + (TOUCH_JUDGE_GOOD_AREA_MSEC / 1000f),
                ContainsType.Closed);

            _wholeDuration = NoteLoader.GetTouchDuration(Speed);
            _moveDuration = 0.8f * _wholeDuration;
            _displayDuration = 0.2f * _wholeDuration;

#if GODOT
            View.ResetRenderers();
            Transform.localScale = new Vector3(USERSETTING_TOUCH_SCALE, USERSETTING_TOUCH_SCALE, 1f);
            SetFanActive(false);
#endif
            LoadSkin();

#if GODOT
            Transform.localPosition = NoteHelper.GetTouchAreaPosition(SensorPos);
#else
            NoteHelper.Sorting.SetPosition(Transform, NoteHelper.GetTouchAreaPosition(SensorPos));
#endif
            //_pointObject.SetActive(false);
            //_justBorderObject.SetActive(false);

            SetFansColor(new Color(1f, 1f, 1f, 0f));
            SetFansPosition(TouchFanStartDistance);
#if !GODOT
            SetActiveWithoutRenderer(true);
#endif

            for (var i = 0; i < 4; i++)
            {
                NoteHelper.Sorting.Apply(_fanRenderers[i], NoteHelper.Sorting.NoteLayer.Touch, SortOrder - (_fanSpriteSortOrder + i));
            }
            NoteHelper.Sorting.Apply(_pointRenderer, NoteHelper.Sorting.NoteLayer.Touch, SortOrder - _pointBorderSortOrder);
            NoteHelper.Sorting.Apply(_justBorderRenderer, NoteHelper.Sorting.NoteLayer.Touch, SortOrder - _justBorderSortOrder);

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
            var result = new NoteJudgeResult()
            {
                Grade = JudgeResult,
                Diff = JudgeDiff,
                IsEX = IsEX,
                IsBreak = IsBreak,
                IsMine = IsMine
            };
#if !GODOT
            // disable SpriteRenderer
            SetActive(false);

#endif
            if (_isFirework && !result.IsMissOrTooFast)
            {
#if GODOT
                EffectManager.PlayFireworkEffect(Transform.localPosition);
#else
                EffectManager.PlayFireworkEffect(Transform.position);
#endif
            }

            PlayJudgeSFX(result);
            NoteManager.NextTouch(QueueInfo);
#if GODOT
            EffectManager.ResetFeedback(SensorPos, result);
#else
            EffectManager.PlayTouchJudgeResult(SensorPos, result);
#endif
            ObjectCounter.ReportResult(this, result);
#if GODOT
            View.Complete(result);
#else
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
            var skin = MajInstances.SkinManager.GetTouchSkin();

            SetFansMaterial(DefaultMaterial);
            if (IsMine)
            {
                if (IsBreak)
                {
                    SetFansSprite(skin.BreakMine);
                    SetFansMaterial(BreakMaterial);
                    _pointRenderer.sprite = skin.Point_Break_Mine;
                }
                else
                {
                    SetFansSprite(skin.Mine);
                    _pointRenderer.sprite = skin.Point_Mine;
                }
            }
            else
            {
                if (IsBreak)
                {
                    SetFansSprite(skin.Break);
                    SetFansMaterial(BreakMaterial);
                    _pointRenderer.sprite = skin.Point_Break;
                }
                else if (IsEach)
                {
                    SetFansSprite(skin.Each);
                    _pointRenderer.sprite = skin.Point_Each;
                }
                else
                {
                    SetFansSprite(skin.Normal);
                    _pointRenderer.sprite = skin.Point_Normal;
                }
            }
            _justBorderRenderer.sprite = skin.JustBorder;
        }
        private void TooLateCheck()
        {
            // Too late check
            if (IsEnded || IsJudged || AutoplayMode == AutoplayModeOption.Enable)
            {
                return;
            }

            var isTooLate = GetTimeSpanToJudgeTiming() > TOUCH_JUDGE_GOOD_AREA_MSEC / 1000;

            if (!isTooLate)
            {
                if (GroupInfo is not null)
                {
                    if (GroupInfo.SharedGrade is JudgeGrade grade)
                    {
                        IsJudged = true;
                        JudgeResult = grade;
                        JudgeDiff = GroupInfo.JudgeDiff;
                        End();
                    }
                }
            }
            else
            {
                JudgeResult = JudgeGrade.Miss;
                IsJudged = true;
                End();
            }
        }
        private void Check()
        {
            if (IsEnded || !IsInited)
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
                RegisterGrade();
                End();
            }
        }
        private void MineCheck()
        {
            if (!IsMine || IsEnded || !IsInited || IsJudged)
            {
                return;
            }
            if (GetTimeSpanToJudgeTiming() > 0)
            {
                IsJudged = true;
                JudgeResult = JudgeGrade.Perfect;
                End();
            }
        }
        protected override void Autoplay()
        {
            if (IsMine)
            {
                return;
            }
            switch (AutoplayMode)
            {
                case AutoplayModeOption.Enable:
                    base.Autoplay();
                    if (IsJudged)
                    {
                        End();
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
            if (IsJudged)
            {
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
        private void RegisterGrade()
        {
            GroupInfo?.RegisterHead(JudgeResult, JudgeDiff);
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
            using (UnityProfiler.Create("TouchDrop.OnPreUpdate"))
#endif
            {
                TooLateCheck();
                Check();
                MineCheck();
                Autoplay();
            }
        }
#if !GODOT
        [OnUpdate]
#endif
        internal void OnUpdate()
        {
#if !GODOT
            using (UnityProfiler.Create("TouchDrop.OnUpdate"))
#endif
            {
                var timing = GetTimeSpanToArriveTiming();

                switch (State)
                {
                    case NoteStatus.Inited:
                        if (-timing < _wholeDuration)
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
                            if (-timing < _moveDuration)
                            {
#if GODOT
                                SetFansColor(Godot.Colors.White);
#else
                                SetFansColor(Color.white);
#endif
                                State = NoteStatus.Running;
                                goto case NoteStatus.Running;
                            }
                            var alpha = ((_wholeDuration + timing) / _displayDuration).Clamp(0, 1);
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
                            var pow = -Mathf.Exp(8 * (timing * 0.43f / _moveDuration) - 0.85f) + 0.42f;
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
                                SetJustBorderActive(true);
                                State = NoteStatus.Arrived;
                            }
                            else
                            {
                                SetFansPosition(distance);
                            }
                        }
                        return;
                    case NoteStatus.Arrived:
                        return;
                }
            }
        }
        protected override void Judge(float currentSec)
        {
            if (IsJudged)
                return;

            var diffSec = currentSec - JudgeTimingWithOffset;
            var isFast = diffSec < 0;
            JudgeDiff = diffSec * 1000;
            var diffMSec = MathF.Abs(diffSec * 1000);

            if (isFast && diffMSec > TOUCH_JUDGE_SEG_1ST_PERFECT_MSEC)
                return;

            var result = NoteJudgment.Touch(diffMSec);
            ConvertJudgeGrade(ref result);
            JudgeResult = result;
            IsJudged = true;
        }

#if !GODOT
        public override void SetActive(bool state)
        {
            if (Active == state)
                return;
            base.SetActive(state);
            SetFanActive(state);
            SetJustBorderActive(state);
            SetPointActive(state);
            Active = state;
        }
        private void SetActiveWithoutRenderer(bool state)
        {
            base.SetActive(state);
        }
        private void SetActiveWithRenderer(bool state)
        {
            base.SetActive(state);
            SetFanActive(state);
            SetJustBorderActive(state);
            SetPointActive(state);
        }
#endif
        private void SetFanActive(bool state)
        {
            for(var i = 0; i < _fanRenderers.Length; i++)
            {
                _fanRenderers[i].enabled = state;
            }
        }
        private void SetPointActive(bool state)
        {
            _pointRenderer.enabled = state;
        }
        private void SetJustBorderActive(bool state)
        {
            _justBorderRenderer.enabled = state;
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
        private Vector3 GetAngle(int index)
        {
#if GODOT
            var angle = index * (Mathf.Pi / 2);
#else
            var angle = index * (Mathf.PI / 2);
#endif
#if GODOT
            return new Vector3(Mathf.Sin(angle), Mathf.Cos(angle), 0f);
#else
            return new Vector3(Mathf.Sin(angle), Mathf.Cos(angle));
#endif
        }
        private void SetFansColor(Color color)
        {
            foreach (var fan in _fanRenderers) fan.color = color;
        }
#if GODOT
        /// <summary>Replaces all four fan textures with the source skin's selected sprite.</summary>
        /// <param name="sprite">Texture region or null when the skin omits the sprite.</param>
        private void SetFansSprite(Sprite? sprite)
#else
        private void SetFansSprite(Sprite sprite)
#endif
        {
            for (var i = 0; i < 4; i++)
                _fanRenderers[i].sprite = sprite;
        }
        private void SetFansMaterial(Material material)
        {
            for (var i = 0; i < 4; i++)
                _fanRenderers[i].sharedMaterial = material;
        }

        protected override void PlaySFX()
        {
            PlayJudgeSFX(new NoteJudgeResult()
            {
                Grade = JudgeResult,
                IsBreak = IsBreak,
                IsEX = IsEX,
                Diff = JudgeDiff
            });
        }
        protected override void PlayJudgeSFX(in NoteJudgeResult judgeResult)
        {
            if (judgeResult.IsBreak || judgeResult.IsMine)
            {
                AudioEffMana.PlayTapSound(judgeResult);
            }
            else
            {
                if(judgeResult.Grade != JudgeGrade.Miss)
                    AudioEffMana.PlayTouchSound();
            }
            if (_isFirework)
            {
                if (judgeResult.IsMissOrTooFast)
                    return;
                AudioEffMana.PlayHanabiSound();
            }
        }
    }
}
