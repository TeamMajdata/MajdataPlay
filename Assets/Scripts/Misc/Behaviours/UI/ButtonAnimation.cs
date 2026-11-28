using LitMotion;
using LitMotion.Extensions;
using MajdataPlay.IO;
using System;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

#nullable enable
namespace MajdataPlay.Behaviours.UI
{
    /// <summary>
    /// Animates the scale of a UI button: the press, hold and release feedback, and the extend and retract
    /// transitions between the shown and the hidden state driven by <see cref="SetActive(bool)"/>.
    /// </summary>
    /// <remarks>
    /// The component follows the <see cref="MajComponent"/> contract: <see cref="SetActive(bool)"/> toggles the
    /// <see cref="MajComponent.Active"/> flag and the layer of the GameObject instead of its active state, so the
    /// GameObject keeps running while it is logically hidden and the retract animation can still finish.
    /// </remarks>
    public class ButtonAnimation : MajComponent
    {
        /// <summary>The sensors that press the button.</summary>
        [SerializeField]
        [FormerlySerializedAs("BindSensor")]
        private SensorArea[] _bindSensor = Array.Empty<SensorArea>();

        /// <summary>The button zones that press the button.</summary>
        [SerializeField]
        [FormerlySerializedAs("BindButton")]
        private ButtonZone[] _bindButton = Array.Empty<ButtonZone>();

        /// <summary>The time in seconds a press has to last before it counts as completed; zero means a click.</summary>
        [SerializeField]
        [FormerlySerializedAs("HoldTriggerTime")]
        private float _holdTriggerTime = 0f;

        /// <summary>The uniform local scale of the shown and released button.</summary>
        [SerializeField]
        [FormerlySerializedAs("ReleasedScale")]
        private float _releasedScale = 1f;

        /// <summary>The uniform local scale of the pressed button.</summary>
        [SerializeField]
        [FormerlySerializedAs("PressedScale")]
        private float _pressedScale = 0.9f;

        /// <summary>The uniform local scale the button retracts to when it is hidden.</summary>
        [SerializeField]
        private float _collapsedScale = 0f;

        /// <summary>The duration in seconds of the press, release and extend animations.</summary>
        [SerializeField]
        [FormerlySerializedAs("AnimationDuration")]
        private float _animationDuration = InputManager.UI_CLICK_ANIMATION_DURATION_SEC;

        /// <summary>The easing applied to every scale animation.</summary>
        [SerializeField]
        [FormerlySerializedAs("EaseType")]
        private Ease _easeType = Ease.OutQuad;

        /// <summary>The radial ring that fills up while the button is held, or null when the button cannot be held.</summary>
        [SerializeField]
        [FormerlySerializedAs("HoldCircle")]
        private Image? _holdCircle;

        /// <summary>The ring color at the beginning of a hold.</summary>
        [SerializeField]
        [FormerlySerializedAs("StartColor")]
        private Color _startColor = Color.white;

        /// <summary>The ring color reached when the hold completes.</summary>
        [SerializeField]
        [FormerlySerializedAs("EndColor")]
        private Color _endColor = Color.green;

        /// <summary>The time in seconds the current hold has lasted.</summary>
        private float _holdTimer = 0f;
        /// <summary>Whether the current hold has already filled the ring.</summary>
        private bool _holdCompleted = false;
        /// <summary>The motion that fills the hold ring.</summary>
        private MotionHandle _holdMotion;
        /// <summary>The motion that drives the local scale of the button.</summary>
        private MotionHandle _scaleMotion;

        /// <summary>
        /// Shows and extends the button whenever the GameObject becomes enabled, so an activation of the GameObject
        /// looks the same as <see cref="SetActive(bool)"/> with <see langword="true"/>.
        /// </summary>
        private void OnEnable()
        {
            base.SetActive(true);
            ResetHoldState();
            PlayExtendAnimation();
        }

        /// <summary>
        /// Stops every running animation and leaves the button at the scale of its current state.
        /// </summary>
        private void OnDisable()
        {
            CancelScaleMotion();
            ResetHoldState();

            var restingScale = Active ? _releasedScale : _collapsedScale;
            transform.localScale = new Vector3(restingScale, restingScale, restingScale);
        }

        private void Start()
        {
            if (_holdCircle is null)
            {
                return;
            }

            _holdCircle.type = Image.Type.Filled;
            _holdCircle.fillMethod = Image.FillMethod.Radial360;
            _holdCircle.fillOrigin = (int)Image.Origin360.Top;
            _holdCircle.fillClockwise = true;

            _holdCircle.fillAmount = 0f;
            _holdCircle.color = _startColor;
        }

        private void Update()
        {
            // A retracted button stays enabled, so its input has to be ignored explicitly.
            if (!Active)
            {
                return;
            }

            var isDown = false;
            var isUp = false;
            var isPressed = false;

            foreach (var button in _bindButton)
            {
                ref readonly var state = ref InputManager.GetButtonState(button);
                isDown |= state.PressedThisFrame;
                isUp |= state.ReleasedThisFrame;
                isPressed |= state.IsPressed;
            }

            foreach (var sensor in _bindSensor)
            {
                ref readonly var state = ref InputManager.GetSensorState(sensor);
                isDown |= state.PressedThisFrame;
                isUp |= state.ReleasedThisFrame;
                isPressed |= state.IsPressed;
            }

            // -------------------------
            // 按下缩放动画
            // -------------------------
            if (isDown)
            {
                PlayPressScaleAnimation(_holdTriggerTime <= 0f);
                if (_holdTriggerTime > 0f)
                {
                    _holdTimer = 0f;
                    _holdCompleted = false;
                    if (_holdCircle != null)
                    {
                        _holdMotion.TryCancel();
                        _holdCircle.fillAmount = 0f;
                        _holdCircle.color = _startColor;
                    }
                }
            }

            // -------------------------
            // 松开缩放动画 + 圆环清零
            // -------------------------
            if (isUp && !isPressed && _holdTriggerTime > 0f)
            {
                CancelScaleMotion();
                PlayReleaseScaleAnimation();

                _holdTimer = 0f;

                if (!_holdCompleted && _holdCircle is not null)
                {
                    var circle = _holdCircle;
                    _holdMotion.TryCancel();
                    _holdMotion = LMotion
                        .Create(circle.fillAmount, 0f, 0.15f)
                        .WithEase(Ease.OutQuad)
                        .Bind(value =>
                        {
                            circle.fillAmount = value;
                            circle.color = Color.Lerp(_startColor, _endColor, value);
                        });
                }

                _holdCompleted = false;
            }

            // -------------------------
            // 按住计时 + 圆环填充（带 LitMotion 缓动 + 颜色渐变）
            // -------------------------
            if (isPressed && _holdTriggerTime > 0f && !_holdCompleted)
            {
                _holdTimer += Time.deltaTime;
                float targetFill = Mathf.Clamp01(_holdTimer / _holdTriggerTime);

                if (targetFill >= 1f)
                {
                    _holdCompleted = true;
                    if (_holdCircle is not null)
                    {
                        _holdMotion.TryCancel();
                        _holdCircle.fillAmount = 1f;
                        _holdCircle.color = _endColor;
                        _holdMotion = LMotion.Create(_endColor.a, 0f, 0.15f)
                            .WithEase(Ease.OutQuad)
                            .BindToColorA(_holdCircle);
                    }
                    return;
                }

                if (_holdCircle is not null)
                {
                    var circle = _holdCircle;
                    _holdMotion.TryCancel();
                    _holdMotion = LMotion
                        .Create(circle.fillAmount, targetFill, 0.15f)
                        .WithEase(Ease.OutQuad)
                        .Bind(value =>
                        {
                            circle.fillAmount = value;
                            circle.color = Color.Lerp(_startColor, _endColor, value);
                        });
                }
            }
        }

        /// <summary>
        /// Shows the button with the extend animation, or hides it with the retract animation.
        /// </summary>
        /// <param name="state">Whether the button should be shown.</param>
        /// <remarks>
        /// The call is idempotent for the state the button is already in. A call that arrives while the opposite
        /// animation is still running cancels it and reverses from the current scale, so rapid toggling never snaps
        /// the button. Hiding is applied to the layer only after the retract animation finished.
        /// </remarks>
        public override void SetActive(bool state)
        {
            if (Active == state)
            {
                return;
            }

            if (state)
            {
                base.SetActive(true);
                ResetHoldState();
                PlayExtendAnimation();
                return;
            }

            // The Active flag drops at once so the retracted button stops reacting to input, but the layer is kept
            // visible until the animation ends, otherwise the retract would not be rendered.
            Active = false;
            ResetHoldState();
            PlayRetractAnimation();
        }

        /// <summary>Starts the extend animation from the current scale towards the released scale.</summary>
        private void PlayExtendAnimation()
        {
            PlayScaleAnimation(_releasedScale);
        }

        /// <summary>
        /// Starts the retract animation from the current scale towards the collapsed scale and hides the button
        /// when it finished.
        /// </summary>
        private void PlayRetractAnimation()
        {
            PlayScaleAnimation(_collapsedScale, OnRetractCompleted);
        }

        /// <summary>Hides the layer of the button after a retract that was not interrupted by a later show.</summary>
        private void OnRetractCompleted()
        {
            if (!Active)
            {
                base.SetActive(false);
            }
        }

        /// <summary>Starts a scale animation towards a uniform local scale.</summary>
        /// <param name="targetScale">The uniform local scale to reach.</param>
        /// <param name="onComplete">An optional callback invoked only when the animation finishes naturally.</param>
        private void PlayScaleAnimation(float targetScale, Action? onComplete = null)
        {
            CancelScaleMotion();

            var target = new Vector3(targetScale, targetScale, targetScale);
            var builder = LMotion
                .Create(transform.localScale, target, GetScaleAnimationDuration(targetScale))
                .WithEase(_easeType);
            if (onComplete is not null)
            {
                builder = builder.WithOnComplete(onComplete);
            }
            _scaleMotion = builder.BindToLocalScale(transform);
        }

        /// <summary>
        /// Calculates how long the animation towards a scale should last.
        /// </summary>
        /// <param name="targetScale">The uniform local scale to reach.</param>
        /// <returns>
        /// The remaining share of <see cref="_animationDuration"/>, so an interrupted animation travels the rest of
        /// the way at the same speed instead of slowing down.
        /// </returns>
        private float GetScaleAnimationDuration(float targetScale)
        {
            if (_animationDuration <= 0f)
            {
                return 0f;
            }

            var span = Mathf.Abs(_releasedScale - _collapsedScale);
            if (span <= Mathf.Epsilon)
            {
                return _animationDuration;
            }

            var remaining = Mathf.Abs(targetScale - transform.localScale.x);
            return _animationDuration * Mathf.Clamp01(remaining / span);
        }

        /// <summary>Starts the press animation, optionally releasing the button when it finished.</summary>
        /// <param name="autoRelease">Whether the button releases itself after the press.</param>
        private void PlayPressScaleAnimation(bool autoRelease)
        {
            var pressedScale = new Vector3(_pressedScale, _pressedScale, _pressedScale);
            CancelScaleMotion();
            _scaleMotion = LMotion.Create(transform.localScale, pressedScale, _animationDuration)
                .WithEase(_easeType)
                .WithOnComplete(() =>
                {
                    if (autoRelease)
                    {
                        PlayReleaseScaleAnimation();
                    }
                })
                .BindToLocalScale(transform);
        }

        /// <summary>Starts the release animation towards the released scale.</summary>
        private void PlayReleaseScaleAnimation()
        {
            var releasedScale = new Vector3(_releasedScale, _releasedScale, _releasedScale);
            CancelScaleMotion();
            _scaleMotion = LMotion.Create(transform.localScale, releasedScale, _animationDuration)
                .WithEase(_easeType)
                .BindToLocalScale(transform);
        }

#if UNITY_EDITOR
        /// <summary>Previews the press and release cycle without changing the shown state.</summary>
        public void PlayClickAnimationPreview()
        {
            CancelScaleMotion();
            transform.localScale = new Vector3(_releasedScale, _releasedScale, _releasedScale);
            PlayPressScaleAnimation(true);
        }

        /// <summary>Previews the extend animation without changing the shown state.</summary>
        public void PlayExtendAnimationPreview()
        {
            PlayExtendAnimation();
        }

        /// <summary>Previews the retract animation without changing the shown state.</summary>
        public void PlayRetractAnimationPreview()
        {
            PlayScaleAnimation(_collapsedScale);
        }

        /// <summary>Stops a running preview and restores the scale it started from.</summary>
        /// <param name="restoreScale">The local scale to restore.</param>
        public void StopAnimationPreview(Vector3 restoreScale)
        {
            CancelScaleMotion();
            transform.localScale = restoreScale;
        }
#endif

        /// <summary>Cancels the running scale animation, if any.</summary>
        private void CancelScaleMotion()
        {
            _scaleMotion.TryCancel();
        }

        /// <summary>Clears the hold timer and the progress of the hold ring.</summary>
        private void ResetHoldState()
        {
            _holdTimer = 0f;
            _holdCompleted = false;
            _holdMotion.TryCancel();

            if (_holdCircle != null)
            {
                _holdCircle.fillAmount = 0f;
                _holdCircle.color = _startColor;
            }
        }
    }
}
