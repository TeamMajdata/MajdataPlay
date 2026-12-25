using MajdataPlay.Buffers;
using MajdataPlay.Diagnostics;
using MajdataPlay.Game.Notes;
using MajdataPlay.IO;
using MajdataPlay.Numerics;
using MajdataPlay.Scenes.Game.Buffers;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Scenes.Game.Utils;
using MajdataPlay.Settings;
using MajdataPlay.Utils;
using System;
using System.Runtime.CompilerServices;
#if GODOT
using Mathf = Godot.Mathf;
using NoteSprite = MajdataPlay.GodotPlayer.NoteSprite;
using Vector2 = Godot.Vector2;
using Vector3 = Godot.Vector3;
#else
using UnityEngine;
using UnityEngine.Profiling;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Behaviours
{
#if GODOT
    internal sealed class TapDrop : NoteDrop, IDistanceProvider, INoteQueueMember<TapQueueInfo>, IPoolableNote<TapPoolingInfo, TapQueueInfo>
#else
    internal sealed class TapDrop : NoteDrop, IDistanceProvider, INoteQueueMember<TapQueueInfo>, IPoolableNote<TapPoolingInfo, TapQueueInfo>, IMajComponent
#endif
    {
        public TapQueueInfo QueueInfo { get; set; } = TapQueueInfo.Default;
        public float RotateSpeed { get; set; } = 0f;
        public bool IsDouble { get; set; } = false;
        public bool IsStar { get; set; } = false;
        public float Distance { get; set; } = -100;

#if !GODOT
        [SerializeField]
        GameObject _tapLinePrefab;

#endif
        EachLineBinding? _eachLineBinding;
#if GODOT
        /// <summary>Maps the source ring renderer to the corresponding canvas sprite.</summary>
        private NoteSprite _thisRenderer => View.Body;

        /// <summary>Maps the source note transform to the corresponding canvas sprite.</summary>
        private NoteSprite Transform => View.Body;

        /// <summary>Maps the source EX renderer to the corresponding canvas sprite.</summary>
        private NoteSprite _exRenderer => View.Overlay;

        /// <summary>Maps the source guide renderer to the corresponding canvas sprite.</summary>
        private NoteSprite _tapLineRenderer => View.Guide;

        /// <summary>Maps the source guide transform to the corresponding canvas sprite.</summary>
        private NoteSprite _tapLineTransform => View.Guide;

        /// <summary>Reads the same setting that the original Awake callback captures.</summary>
        private readonly bool _isStarRotation = MajEnv.UserSettings.Game.StarRotation;
#else

        Transform _tapLineTransform;
        GameObject _tapLineObject;
        GameObject _exObject;


        SpriteRenderer _thisRenderer;
        SpriteRenderer _exRenderer;
        SpriteRenderer _tapLineRenderer;
        NotePoolManager _notePoolManager;

        bool _isStarRotation = false;

#endif
        ButtonZone? _buttonPos;

        Vector3 _innerPos = NoteHelper.GetTapPosition(1, 1.225f);
        Vector3 _outerPos = NoteHelper.GetTapPosition(1, 4.8f);

        const int TAP_SPRITE_SORT_ORDER = 1;
        const int TAP_EX_SORT_ORDER = 0;

#if GODOT
        /// <summary>Controls the initial scaling interval of the current chart.</summary>
        private readonly float _noteAppearRate = MajEnv.UserSettings.Game.NoteAppearRate;
#else
        float _noteAppearRate = 0.265f;
        //readonly float _touchPanelOffset = MajEnv.UserSetting?.Judge.TouchPanelOffset ?? 0;

        protected override void Awake()
        {
            base.Awake();
            _noteAppearRate = MajEnv.UserSettings.Game.NoteAppearRate;
            _isStarRotation = UserSettings.Game.StarRotation;
            _notePoolManager = FindAnyObjectByType<NotePoolManager>();
            _thisRenderer = GetComponent<SpriteRenderer>();

            _exObject = Transform.GetChild(0).gameObject;
            _exRenderer = _exObject.GetComponent<SpriteRenderer>();

            _tapLineObject = Instantiate(_tapLinePrefab, NoteManager.gameObject.transform.GetChild(7));
            _tapLineObject.SetActive(true);
            _tapLineRenderer = _tapLineObject.GetComponent<SpriteRenderer>();
            _tapLineTransform = _tapLineObject.transform;

            Transform.localScale = new Vector3(0f, 0f, 1f);

            SetActiveWithRenderer(false);
        }
#endif
        public void Init(TapPoolingInfo poolingInfo)
        {
            if (State >= NoteStatus.Inited && State < NoteStatus.End)
            {
                return;
            }
            _eachLineBinding = poolingInfo.EachLineBinding;
            if (_eachLineBinding is not null)
            {
                _eachLineBinding.Bind(this);
            }
            StartPos = poolingInfo.StartPos;
            Timing = poolingInfo.Timing;
            JudgeTiming = Timing;
            SortOrder = poolingInfo.NoteSortOrder;
            Speed = poolingInfo.Speed;
            IsEach = poolingInfo.IsEach;
            IsBreak = poolingInfo.IsBreak;
            IsEX = poolingInfo.IsEX;
            IsMine = poolingInfo.IsMine;
            QueueInfo = poolingInfo.QueueInfo;
            IsStar = poolingInfo.IsStar;
            IsDouble = poolingInfo.IsDouble;
            RotateSpeed = poolingInfo.RotateSpeed;
            IsJudged = false;
            Distance = -100;
            _innerPos = NoteHelper.GetTapPosition(StartPos, 1.225f);
            _outerPos = NoteHelper.GetTapPosition(StartPos, 4.8f);
            SensorPos = (SensorArea)(StartPos - 1);
            _buttonPos = SensorPos.ToButtonZone();
            if (IsMine)
            {
                JudgableRange = new(JudgeTimingWithOffset - (TAP_JUDGE_SEG_3RD_PERFECT_MSEC / 1000), JudgeTimingWithOffset + (TAP_JUDGE_SEG_3RD_PERFECT_MSEC / 1000), ContainsType.Closed);
            }
            else
            {
                JudgableRange = new(JudgeTimingWithOffset - (TAP_JUDGE_GOOD_AREA_MSEC / 1000), JudgeTimingWithOffset + (TAP_JUDGE_GOOD_AREA_MSEC / 1000), ContainsType.Closed);
            }

#if GODOT
            View.ResetRenderers();
#else
            Transform.rotation = Quaternion.Euler(0, 0, -22.5f + (-45f * (StartPos - 1)));
            Transform.localScale = new Vector3(0f, 0f, 1f);

            _tapLineObject.transform.rotation = Quaternion.Euler(0, 0, -22.5f + (-45f * (StartPos - 1)));
#endif
            NoteHelper.Sorting.Apply(_thisRenderer, NoteHelper.Sorting.NoteLayer.Tap, SortOrder - TAP_SPRITE_SORT_ORDER);
#if GODOT
            const float bodyDepth = 0f;
#else
            var bodyDepth = Transform.localPosition.z;
#endif
            NoteHelper.Sorting.Apply(_exRenderer, NoteHelper.Sorting.NoteLayer.Tap, SortOrder - TAP_EX_SORT_ORDER, parentZIndex: bodyDepth);
            NoteHelper.Sorting.Apply(_tapLineRenderer, NoteHelper.Sorting.NoteLayer.TapLines);

            LoadSkin();
#if !GODOT
            SetActiveWithoutRenderer(true);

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
            
            if (_eachLineBinding is not null)
            {
                _eachLineBinding.Unbind(this);
                _eachLineBinding = null;
            }
#if !GODOT
            SetActive(false);
#endif
            var result = new NoteJudgeResult()
            {
                Grade = JudgeResult,
                IsBreak = IsBreak,
                IsMine = IsMine,
                IsEX = IsEX,
                Diff = JudgeDiff
            };
            PlayJudgeSFX(result);
            EffectManager.PlayTapJudgeResult(StartPos, result);
            //MajDebug.LogDebug($"Note index: {QueueInfo.Index}");
            NoteManager.NextNote(QueueInfo);
            ObjectCounter.ReportResult(this, result);
#if GODOT
            View.Complete(result);
#else
            _notePoolManager.Collect(this);
#endif
        }
        protected override void PlaySFX()
        {
            PlayJudgeSFX(new NoteJudgeResult()
            {
                Grade = JudgeResult,
                IsBreak = IsBreak,
                IsEX = IsEX,
                IsMine = IsMine,
                Diff = JudgeDiff
            });
        }
        protected override void PlayJudgeSFX(in NoteJudgeResult judgeResult)
        {
            AudioEffMana.PlayTapSound(judgeResult);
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
            using (UnityProfiler.Create("TapDrop.OnPreUpdate"))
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
            using (UnityProfiler.Create("TapDrop.OnUpdate"))
#endif
            {
                var timing = GetTimeSpanToArriveTiming();
                var distance = timing * Speed + 4.8f;
                var scaleRate = _noteAppearRate;
                var destScale = distance * scaleRate + (1 - scaleRate * 1.225f);

                switch (State)
                {
                    case NoteStatus.Inited:
                        if (destScale >= 0f)
                        {
#if GODOT
                            Transform.localPosition = _innerPos;
#else
                            NoteHelper.Sorting.SetPosition(Transform, _innerPos);
#endif
                            _tapLineTransform.localScale = new Vector3(1.225f / 4.8f, 1.225f / 4.8f, 1f);
                            SetNoteRendererActive(true);
                            SetExRendererActive(true);
                            State = NoteStatus.Scaling;
                            goto case NoteStatus.Scaling;
                        }
                        return;
                    case NoteStatus.Scaling:
                        {
                            if (destScale > 0.3f)
                            {
                                SetTapLineActive(true);
                            }
                            if (distance < 1.225f)
                            {
                                Distance = distance;
                                Transform.localScale = new Vector3(destScale * USERSETTING_TAP_SCALE, destScale * USERSETTING_TAP_SCALE, 1f);
                            }
                            else
                            {
                                Transform.localScale = new Vector3(USERSETTING_TAP_SCALE, USERSETTING_TAP_SCALE, 1f);
                                State = NoteStatus.Running;
                                goto case NoteStatus.Running;
                            }
                        }
                        break;
                    case NoteStatus.Running:
                        {
                            Distance = distance;
#if GODOT
                            Transform.localPosition = _outerPos * (distance / 4.8f);
#else
                            NoteHelper.Sorting.SetPosition(Transform, _outerPos * (distance / 4.8f));
#endif
                            var lineScale = Mathf.Abs(distance / 4.8f);
                            _tapLineTransform.localScale = new Vector3(lineScale, lineScale, 1f);
                        }
                        break;
                    default:
                        return;
                }
                if (IsStar)
                {
                    if (NoteController.IsStart && _isStarRotation)
                    {
#if GODOT
                        View.Spin += RotateSpeed * MajTimeline.DeltaTime;
#else
                        Transform.Rotate(0f, 0f, RotateSpeed * MajTimeline.DeltaTime);
#endif
                    }
                }
            }
        }
        protected override void Autoplay()
        {
            if (IsMine)
            {
                return;
            }
            switch(AutoplayMode)
            {
                case AutoplayModeOption.Enable:
                    base.Autoplay();
                    if(IsJudged)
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
            if (IsJudged || !IsAutoplay)
            {
                return;
            }
            else if (!NoteManager.IsCurrentNoteJudgeable(QueueInfo))
            {
                return;
            }
            else if (GetTimeSpanToArriveTiming() < (-FRAME_LENGTH_SEC * 2 + FRAME_LENGTH_SEC / 2))
            {
                return;
            }
            var isBtnFirst = AutoplayMode == AutoplayModeOption.DJAuto_ButtonRing_First;

            NoteManager.SimulateRingClick(_buttonPos, SensorPos, isBtnFirst, USERSETTING_DJAUTO_POLICY);
        }
        
        private void TooLateCheck()
        {
            // Too late check
            if (IsJudged || IsEnded || AutoplayMode == AutoplayModeOption.Enable)
            {
                return;
            }

            var timing = GetTimeSpanToJudgeTiming();
            var isTooLate = timing > TAP_JUDGE_GOOD_AREA_MSEC / 1000;

            if (isTooLate)
            {
                //MajDebug.LogWarning("Note too late");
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

            if (NoteManager.TryUseButtonClickEvent(_buttonPos, ThisFrameSec, out var buttonTime, JudgableRange))
            {
                Judge(buttonTime);
            }
            else if (NoteManager.TryUseSensorClickEvent(SensorPos, ThisFrameSec, out var sensorTime,
                                                       USERSETTING_TOUCHPANEL_OFFSET_SEC, JudgableRange))
            {
                Judge(sensorTime);
            }
            else
            {
                return;
            }

            if (IsJudged)
            {
                if(IsMine)
                {
                    if(JudgeResult >= JudgeGrade.Perfect)
                    {
                        JudgeResult = JudgeGrade.TooFast;
                    }
                    else
                    {
                        JudgeResult = JudgeGrade.Miss;
                    }
                }
                //MajDebug.LogError("Note is judged");
                End();
            }
        }
        private void MineCheck()
        {
            if (!IsMine || IsEnded || !IsInited || IsJudged)
            {
                return;
            }
            if (GetTimeSpanToJudgeTiming() > TAP_JUDGE_SEG_3RD_PERFECT_MSEC / 1000)
            {
                IsJudged = true;
                JudgeResult = JudgeGrade.Perfect;
                End();
            }
        }
#if GODOT
        /// <summary>Resolves the source skin on the current Godot sprite slots.</summary>
        private void LoadSkin()
#else
        protected override void LoadSkin()
#endif
        {
            if (IsStar)
            {
                LoadStarSkin();
            }
            else
            {
                LoadTapSkin();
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
            SetNoteRendererActive(state);
            SetExRendererActive(state);
            SetTapLineActive(state);
        }
#endif
        private void SetNoteRendererActive(bool state)
        {
            _thisRenderer.enabled = state;
        }
        private void SetExRendererActive(bool state)
        {
            if(state)
            {
                _exRenderer.enabled = IsEX;
            }
            else
            {
                _exRenderer.enabled = false;
            }
        }
        private void SetTapLineActive(bool state)
        {
            _tapLineRenderer.enabled = state;
        }
        private void LoadTapSkin()
        {
            var skin = MajInstances.SkinManager.GetTapSkin();

            if (IsMine)
            {
                _thisRenderer.sprite = skin.Mine;
                _thisRenderer.sharedMaterial = DefaultMaterial;
                _exRenderer.sprite = skin.Ex;
                _exRenderer.color = skin.ExEffects[0];
                _tapLineRenderer.sprite = skin.GuideLines[0];
                if (IsEach)
                {
                    _tapLineRenderer.sprite = skin.GuideLines[1];
                }
                if (IsBreak)
                {
                    _thisRenderer.sprite = skin.BreakMine;
                    _thisRenderer.sharedMaterial = BreakMaterial;
                    _tapLineRenderer.sprite = skin.GuideLines[2];
                    _exRenderer.color = skin.ExEffects[2];
                }
            }
            else
            {
                _thisRenderer.sprite = skin.Normal;
                _thisRenderer.sharedMaterial = DefaultMaterial;
                _exRenderer.sprite = skin.Ex;
                _exRenderer.color = skin.ExEffects[0];
                _tapLineRenderer.sprite = skin.GuideLines[0];
                if (IsEach)
                {
                    _thisRenderer.sprite = skin.Each;
                    _tapLineRenderer.sprite = skin.GuideLines[1];
                    _exRenderer.color = skin.ExEffects[1];
                }
                if (IsBreak)
                {
                    _thisRenderer.sprite = skin.Break;
                    _thisRenderer.sharedMaterial = BreakMaterial;
                    _tapLineRenderer.sprite = skin.GuideLines[2];
                    _exRenderer.color = skin.ExEffects[2];
                }
            }
        }
        private void LoadStarSkin()
        {
            var skin = MajInstances.SkinManager.GetStarSkin();
            _thisRenderer.sharedMaterial = DefaultMaterial;
            _exRenderer.color = skin.ExEffects[0];
            _tapLineRenderer.sprite = skin.GuideLines[0];

            if (IsMine)
            {
                if (IsDouble)
                {
                    _thisRenderer.sprite = skin.DoubleMine;
                    _exRenderer.sprite = skin.ExDouble;
                    if (IsBreak)
                    {
                        _thisRenderer.sprite = skin.BreakDoubleMine;
                        _thisRenderer.sharedMaterial = BreakMaterial;
                        _tapLineRenderer.sprite = skin.GuideLines[2];
                        _exRenderer.color = skin.ExEffects[2];
                    }
                }
                else
                {
                    _thisRenderer.sprite = skin.Mine;
                    _exRenderer.sprite = skin.Ex;

                    if (IsBreak)
                    {
                        _thisRenderer.sprite = skin.BreakMine;
                        _thisRenderer.sharedMaterial = BreakMaterial;
                        _tapLineRenderer.sprite = skin.GuideLines[2];
                        _exRenderer.color = skin.ExEffects[2];
                    }
                }
            }
            else
            {
                if (IsDouble)
                {
                    _thisRenderer.sprite = skin.Double;
                    _exRenderer.sprite = skin.ExDouble;

                    if (IsEach)
                    {
                        _thisRenderer.sprite = skin.EachDouble;
                        _tapLineRenderer.sprite = skin.GuideLines[1];
                        _exRenderer.color = skin.ExEffects[1];
                    }
                    if (IsBreak)
                    {
                        _thisRenderer.sprite = skin.BreakDouble;
                        _thisRenderer.sharedMaterial = BreakMaterial;
                        _tapLineRenderer.sprite = skin.GuideLines[2];
                        _exRenderer.color = skin.ExEffects[2];
                    }
                }
                else
                {
                    _thisRenderer.sprite = skin.Normal;
                    _exRenderer.sprite = skin.Ex;

                    if (IsEach)
                    {
                        _thisRenderer.sprite = skin.Each;
                        _tapLineRenderer.sprite = skin.GuideLines[1];
                        _exRenderer.color = skin.ExEffects[1];
                    }
                    if (IsBreak)
                    {
                        _thisRenderer.sprite = skin.Break;
                        _thisRenderer.sharedMaterial = BreakMaterial;
                        _tapLineRenderer.sprite = skin.GuideLines[2];
                        _exRenderer.color = skin.ExEffects[2];
                    }
                }
            }
        }
    }
}
