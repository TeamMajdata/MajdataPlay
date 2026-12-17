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
        private float _animationDuration = 0.1f;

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
        /// <summary>The shared hold state behind the hold timer and progress.</summary>
        private UiHoldState _holdState;
        /// <summary>The binding built from the serialized button and sensor arrays, or null when the button has no source.</summary>
        private UiActionBinding? _inputBinding;
        /// <summary>Optional action owned by the active view, observed without sampling or cancelling it.</summary>
        private UiActionBinding? _observedAction;
        /// <summary>Restricts presentation updates to one per published input frame.</summary>
        private UiFrameGate _inputGate;
        /// <summary>Whether the current hold started with a press observed after activation.</summary>
        private bool _isPressObserved;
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
            ApplyShownState(true);
            _inputBinding = null;
            _inputGate = default;
            ResetHoldState();
            PlayExtendAnimation();
        }

        /// <summary>
        /// Stops every running animation and leaves the button at the scale of its current state.
        /// </summary>
        private void OnDisable()
        {
            CancelScaleMotion();
            _inputBinding?.Cancel();
            _inputBinding = null;
            _inputGate = default;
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

        /// <summary>Uses a view's action for feedback, or restores the serialized fallback layout.</summary>
        /// <param name="action">The business action to observe, or null for independent feedback.</param>
        internal void Observe(UiActionBinding? action)
        {
            _observedAction = action;
            _inputBinding?.Cancel();
            _inputBinding = null;
            ResetHoldState();
        }

        private void LateUpdate()
        {
            var frame = InputManager.CurrentUiFrame;
            if (!Active || !_inputGate.TryEnter(frame))
            {
                return;
            }
            if (_observedAction != null)
            {
                if (_observedAction.TryGetSnapshot(frame, out var snapshot))
                {
                    ApplyInput(snapshot);
                }
                else if (_isPressObserved)
                {
                    ResetHoldState();
                    PlayReleaseScaleAnimation();
                }
                return;
            }

            _inputBinding ??= CreateInputBinding();
            if (_inputBinding != null)
            {
                ApplyInput(_inputBinding.Sample(frame));
            }
        }

        /// <summary>Applies a logical action to the button scale and optional progress ring.</summary>
        /// <param name="snapshot">The active view's action or the standalone button's local sample.</param>
        private void ApplyInput(in UiActionSnapshot snapshot)
        {
            var isDown = snapshot.PressedThisFrame;
            var isUp = snapshot.ReleasedThisFrame;
            var isPressed = snapshot.IsPressed;
            if (isDown)
            {
                _isPressObserved = true;
            }
            if (!isPressed)
            {
                _isPressObserved = false;
            }

            // -------------------------
            // 按下缩放动画
            // -------------------------
            if (isDown)
            {
                PlayPressScaleAnimation(_holdTriggerTime <= 0f);
                if (_holdTriggerTime > 0f)
                {
                    _holdState.Cancel();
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

                _holdState.Cancel();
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
            if (isPressed && _isPressObserved && _holdTriggerTime > 0f && !_holdCompleted)
            {
                _holdState.Advance(true, MajTimeline.DeltaTime);
                _holdTimer = _holdState.HeldDuration;
                var targetFill = _holdState.GetProgress(_holdTriggerTime);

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
            SetActiveInternal(state, true, null);
        }

        /// <summary>
        /// Applies a shown or hidden state through the runtime rules, optionally clearing the hold feedback and
        /// invoking a callback when the scale animation finished.
        /// </summary>
        /// <param name="state">Whether the button should be shown.</param>
        /// <param name="resetHoldState">Whether to clear the hold timer and hold ring before the animation.</param>
        /// <param name="onComplete">
        /// The callback invoked when the transition completed naturally, or immediately for an unchanged state.
        /// </param>
        private void SetActiveInternal(bool state, bool resetHoldState, Action? onComplete)
        {
            if (Active == state)
            {
                onComplete?.Invoke();
                return;
            }

            if (state)
            {
                ApplyShownState(true);
                if (resetHoldState)
                {
                    ResetHoldState();
                }
                PlayExtendAnimation(onComplete);
                return;
            }

            // The Active flag drops at once so the retracted button stops reacting to input, but the layer is kept
            // visible until the animation ends, otherwise the retract would not be rendered.
            Active = false;
            _inputBinding?.Cancel();
            if (resetHoldState)
            {
                ResetHoldState();
            }
            PlayRetractAnimation(onComplete);
        }

        /// <summary>Starts the extend animation from the current scale towards the released scale.</summary>
        /// <param name="onComplete">An optional callback invoked only when the animation finishes naturally.</param>
        private void PlayExtendAnimation(Action? onComplete = null)
        {
            PlayScaleAnimation(_releasedScale, onComplete);
        }

        /// <summary>
        /// Starts the retract animation from the current scale towards the collapsed scale and hides the button
        /// when it finished.
        /// </summary>
        /// <param name="onComplete">
        /// An optional callback invoked after the layer was hidden and the animation finished naturally.
        /// </param>
        private void PlayRetractAnimation(Action? onComplete = null)
        {
            if (onComplete is null)
            {
                PlayScaleAnimation(_collapsedScale, OnRetractCompleted);
                return;
            }

            PlayScaleAnimation(_collapsedScale, () =>
            {
                OnRetractCompleted();
                onComplete();
            });
        }

        /// <summary>Hides the layer of the button after a retract that was not interrupted by a later show.</summary>
        private void OnRetractCompleted()
        {
            if (!Active)
            {
                ApplyShownState(false);
            }
        }

        /// <summary>
        /// Applies the shown flag and the layer of the button without depending on the references cached by
        /// <see cref="MajComponent.Awake"/>, so the state preview also works outside Play Mode.
        /// </summary>
        /// <param name="state">Whether the button should be shown.</param>
        private void ApplyShownState(bool state)
        {
            Active = state;
            gameObject.layer = state ? MajEnv.DEFAULT_LAYER : MajEnv.HIDDEN_LAYER;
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
        /// <summary>Whether the enabled/disabled preview is still advancing its state transitions.</summary>
        private bool _isEnabledDisabledPreviewRunning;
        /// <summary>The number of state transitions that remain in the enabled/disabled preview.</summary>
        private int _previewTransitionsRemaining;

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

        /// <summary>
        /// Previews the switch between the enabled and the disabled state: the button starts enabled, retracts to the
        /// disabled state and extends back to the enabled state, changing its layer the same way
        /// <see cref="SetActive(bool)"/> does.
        /// </summary>
        public void PlayEnabledDisabledAnimationPreview()
        {
            CancelScaleMotion();
            ApplyShownState(true);
            transform.localScale = new Vector3(_releasedScale, _releasedScale, _releasedScale);
            _isEnabledDisabledPreviewRunning = true;
            _previewTransitionsRemaining = 2;
            PlayNextEnabledDisabledPreviewTransition();
        }

        /// <summary>Starts the next state transition of the enabled/disabled preview, or stops when all are done.</summary>
        private void PlayNextEnabledDisabledPreviewTransition()
        {
            if (!_isEnabledDisabledPreviewRunning)
            {
                return;
            }
            if (_previewTransitionsRemaining <= 0)
            {
                _isEnabledDisabledPreviewRunning = false;
                return;
            }

            _previewTransitionsRemaining--;
            SetActiveInternal(!Active, false, OnEnabledDisabledPreviewTransitionCompleted);
        }

        /// <summary>Continues the enabled/disabled preview after the current transition finished naturally.</summary>
        private void OnEnabledDisabledPreviewTransitionCompleted()
        {
            PlayNextEnabledDisabledPreviewTransition();
        }

        /// <summary>Stops a running preview and restores the scale it started from.</summary>
        /// <param name="restoreScale">The local scale to restore.</param>
        public void StopAnimationPreview(Vector3 restoreScale)
        {
            CancelScaleMotion();
            StopEnabledDisabledPreview();
            transform.localScale = restoreScale;
        }

        /// <summary>Stops a running preview and restores its scale, shown state and layer.</summary>
        /// <param name="restoreScale">The local scale to restore.</param>
        /// <param name="restoreActive">The shown state to restore.</param>
        /// <param name="restoreLayer">The layer to restore.</param>
        public void StopAnimationPreview(Vector3 restoreScale, bool restoreActive, int restoreLayer)
        {
            CancelScaleMotion();
            StopEnabledDisabledPreview();
            ApplyShownState(restoreActive);
            gameObject.layer = restoreLayer;
            transform.localScale = restoreScale;
        }

        /// <summary>Cancels the enabled/disabled preview sequence so no pending transition continues.</summary>
        private void StopEnabledDisabledPreview()
        {
            _isEnabledDisabledPreviewRunning = false;
            _previewTransitionsRemaining = 0;
        }
#endif

        /// <summary>Creates the shared input binding from the serialized button and sensor arrays.</summary>
        /// <returns>The binding, or null when the component has no input source.</returns>
        private UiActionBinding? CreateInputBinding()
        {
            var buttonCount = _bindButton?.Length ?? 0;
            var sensorCount = _bindSensor?.Length ?? 0;
            if (buttonCount + sensorCount == 0)
            {
                return null;
            }

            var sources = new UiInputSource[buttonCount + sensorCount];
            for (var i = 0; i < buttonCount; i++)
            {
                sources[i] = UiInputSource.From(_bindButton![i]);
            }
            for (var i = 0; i < sensorCount; i++)
            {
                sources[buttonCount + i] = UiInputSource.From(_bindSensor![i]);
            }
            return new UiActionBinding(UiActionSampling.ControlState, UiActionAggregation.LatchedAny, sources);
        }

        /// <summary>Cancels the running scale animation, if any.</summary>
        private void CancelScaleMotion()
        {
            _scaleMotion.TryCancel();
        }

        /// <summary>Clears the hold timer and the progress of the hold ring.</summary>
        private void ResetHoldState()
        {
            _isPressObserved = false;
            _holdState.Cancel();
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
