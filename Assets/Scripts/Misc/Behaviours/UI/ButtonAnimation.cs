#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
#else
using LitMotion;
using LitMotion.Extensions;
#endif
using MajdataPlay.IO;
using System;
#if !GODOT
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

#endif
#nullable enable
namespace MajdataPlay.Behaviours.UI
{
#if GODOT
    /// <summary>Applies the original frame observations and press behavior to a converted button.</summary>
    internal sealed class ButtonAnimation : IDisposable
    {
        /// <summary>Original transform represented by its exported control.</summary>
        private readonly Control _control;

        /// <summary>Source sensor areas for this control.</summary>
        private readonly SensorArea[] _bindSensor;

        /// <summary>Source cabinet buttons for this control.</summary>
        private readonly ButtonZone[] _bindButton;

        /// <summary>Serialized hold duration, or zero for a click.</summary>
        private readonly float _holdTriggerTime;

        /// <summary>Original released, pressed and collapsed scales.</summary>
        private readonly float _releasedScale, _pressedScale, _collapsedScale;

        /// <summary>Duration of an uninterrupted transition.</summary>
        private readonly float _animationDuration;

        /// <summary>Optional radial image, resolved from the original GameObject reference.</summary>
        private readonly SceneFill? _holdCircle;

        /// <summary>Start and end of the hold gradient.</summary>
        private readonly Color _startColor, _endColor;

        /// <summary>Independent motion handles for radial progress, press feedback and visibility.</summary>
        private Tween? _holdMotion, _scaleMotion, _visibilityMotion;

        /// <summary>Visibility, feedback scale and source canvas alpha.</summary>
        private float _visibility, _feedbackScale, _shownAlpha;

        /// <summary>Whether this button currently accepts action feedback.</summary>
        private bool Active { get; set; }

        /// <summary>Reads the resolved prefab overrides once when the host binds a scene.</summary>
        /// <param name="control">The exported button rectangle.</param>
        /// <exception cref="NotSupportedException">The source button uses an unconverted scale curve.</exception>
        internal ButtonAnimation(Control control)
        {
            _control = control;
            _bindButton = Array.ConvertAll(control.GetMeta("bindButton").AsInt32Array(), value => (ButtonZone)value);
            _bindSensor = Array.ConvertAll(control.GetMeta("bindSensor").AsInt32Array(), value => (SensorArea)value);
            _holdTriggerTime = control.GetMeta("holdTriggerTime").AsSingle();
            _releasedScale = control.GetMeta("releasedScale").AsSingle();
            _pressedScale = control.GetMeta("pressedScale").AsSingle();
            _collapsedScale = control.GetMeta("collapsedScale").AsSingle();
            _animationDuration = control.GetMeta("animationDuration").AsSingle();
            if (control.GetMeta("ease").AsString() != "OutQuad")
            {
                throw new NotSupportedException("Expected an OutQuad button transition.");
            }
            if (control.HasMeta("holdCircle"))
            {
                var path = control.GetMeta("holdCircle").AsString();
                _holdCircle = new SceneFill(control.GetNode<TextureRect>(path));
                _startColor = control.GetMeta("startColor").AsColor();
                _endColor = control.GetMeta("endColor").AsColor();
            }
            _shownAlpha = control.Modulate.A;
            _feedbackScale = _releasedScale;
            Active = control.Visible;
            ResetHoldState();
            ApplyVisibility(0);
            if (Active)
            {
                _waitingForReveal = _animationDuration > 0f && IsSceneCovered();
                if (!_waitingForReveal)
                {
                    PlayVisibilityAnimation(true);
                }
            }
        }

        /// <summary>Checks the transition mask of the persistent session.</summary>
        /// <returns>True while the button ring is behind the scene overlay.</returns>
        private static bool IsSceneCovered()
        {
            return PlayerSession.Instance.IsOuterRingCovered;
        }
#else
    /// <summary>
    /// Animates button presses and holds, and combines scale and opacity for transitions
    /// between the shown and hidden states driven by <see cref="SetActive(bool)"/>.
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
        [FormerlySerializedAs("CollapsedScale")]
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

#endif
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
        /// <summary>Whether the initial fade is waiting for the scene mask to reveal the button ring.</summary>
        private bool _waitingForReveal;
#if !GODOT
        /// <summary>The motion that fills the hold ring.</summary>
        private MotionHandle _holdMotion;
        /// <summary>The independent press or release animation.</summary>
        private MotionHandle _scaleMotion;
        /// <summary>The reversible transition between hidden and shown.</summary>
        private MotionHandle _visibilityMotion;
        /// <summary>The linear position along the visibility transition, from hidden to shown.</summary>
        private float _visibility = 1f;
        /// <summary>The scale the button would have at full visibility, including press feedback.</summary>
        private float _feedbackScale;
        /// <summary>The runtime opacity control shared by the button and its children.</summary>
        private CanvasGroup? _canvasGroup;
        /// <summary>The authored opacity to restore when fully shown.</summary>
        private float _shownAlpha;
        /// <summary>Whether a subsequent enable should show the button again.</summary>
        private bool _hasEnabled;

        protected override void Awake()
        {
            // MajComponent initializes Active from activeSelf, even for logically hidden buttons.
            var initiallyActive = Active;
            base.Awake();
            ApplyShownState(initiallyActive);

            if (!TryGetComponent<CanvasGroup>(out var group))
            {
                group = gameObject.AddComponent<CanvasGroup>();
            }
            _canvasGroup = group;
            _shownAlpha = group.alpha;
            _feedbackScale = _releasedScale;
            ApplyVisibility(initiallyActive && !enabled ? 1f : 0f);
        }

        private void OnEnable()
        {
            var show = _hasEnabled || Active;
            _hasEnabled = true;
            _inputBinding = null;
            _inputGate = default;
            ResetHoldState();
            if (show)
            {
                ApplyShownState(true);
                _waitingForReveal = _animationDuration > 0f && IsSceneCovered();
                if (!_waitingForReveal)
                {
                    PlayVisibilityAnimation(true);
                }
            }
        }

        /// <summary>Checks the transition mask without requiring a switcher in standalone scenes.</summary>
        /// <returns>True while the button ring is behind the scene overlay.</returns>
        private static bool IsSceneCovered()
        {
            var switcher = Majdata<SceneSwitcher>.Instance;
            return switcher != null && switcher.IsOuterRingCovered;
        }

        private void OnDisable()
        {
            _waitingForReveal = false;
            CancelScaleMotion();
            _visibilityMotion.TryCancel();
            _inputBinding?.Cancel();
            _inputBinding = null;
            _inputGate = default;
            ResetHoldState();

            _feedbackScale = _releasedScale;
            ApplyShownState(Active);
            ApplyVisibility(Active ? 1f : 0f);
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

#endif
        /// <summary>Uses a view's action for feedback, or restores the serialized fallback layout.</summary>
        /// <param name="action">The business action to observe, or null for independent feedback.</param>
        internal void Observe(UiActionBinding? action)
        {
            _observedAction = action;
            _inputBinding?.Cancel();
            _inputBinding = null;
            ResetHoldState();
        }

#if GODOT
        /// <summary>Observes the published actions after the scene controller consumes them.</summary>
        internal void LateUpdate()
        {
            if (!_control.IsVisibleInTree())
            {
                if (Active && !_control.Visible)
                {
                    Active = false;
                    _waitingForReveal = false;
                    _inputBinding?.Cancel();
                    ResetHoldState();
                    _visibilityMotion.TryCancel();
                    ApplyVisibility(0);
                }
                return;
            }
            if (!Active && _visibility <= 0)
            {
                SetActive(true);
            }
#else
        private void LateUpdate()
        {
#endif
            if (_waitingForReveal && !IsSceneCovered())
            {
                _waitingForReveal = false;
                PlayVisibilityAnimation(true);
            }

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
                PlayReleaseScaleAnimation();

                _holdState.Cancel();
                _holdTimer = 0f;

                if (!_holdCompleted && _holdCircle is not null)
                {
                    var circle = _holdCircle;
                    _holdMotion.TryCancel();
#if GODOT
                    _holdMotion = Animate(circle.fillAmount, 0f, 0.15f, UpdateCircle);
#else
                    _holdMotion = LMotion
                        .Create(circle.fillAmount, 0f, 0.15f)
                        .WithEase(Ease.OutQuad)
                        .Bind(value =>
                        {
                            circle.fillAmount = value;
                            circle.color = Color.Lerp(_startColor, _endColor, value);
                        });
#endif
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
#if GODOT
                        _holdMotion = Animate(_endColor.A, 0f, 0.15f, FadeCircle);
#else
                        _holdMotion = LMotion.Create(_endColor.a, 0f, 0.15f)
                            .WithEase(Ease.OutQuad)
                            .BindToColorA(_holdCircle);
#endif
                    }
                    return;
                }

                if (_holdCircle is not null)
                {
                    var circle = _holdCircle;
                    _holdMotion.TryCancel();
#if GODOT
                    _holdMotion = Animate(circle.fillAmount, targetFill, 0.15f, UpdateCircle);
#else
                    _holdMotion = LMotion
                        .Create(circle.fillAmount, targetFill, 0.15f)
                        .WithEase(Ease.OutQuad)
                        .Bind(value =>
                        {
                            circle.fillAmount = value;
                            circle.color = Color.Lerp(_startColor, _endColor, value);
                        });
#endif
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
#if GODOT
        public void SetActive(bool state)
        {
#else
        public override void SetActive(bool state)
        {
            if (_canvasGroup == null || !isActiveAndEnabled)
            {
                ApplyShownState(state);
                if (_canvasGroup != null)
                {
                    ApplyVisibility(state ? 1f : 0f);
                }
                return;
            }
#endif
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
                PlayVisibilityAnimation(true, onComplete);
                return;
            }

            // The Active flag drops at once so the retracted button stops reacting to input, but the layer is kept
            // visible until the animation ends, otherwise the retract would not be rendered.
            Active = false;
            _waitingForReveal = false;
            _inputBinding?.Cancel();
            if (resetHoldState)
            {
                ResetHoldState();
            }
            if (_feedbackScale == _releasedScale)
            {
                CancelScaleMotion();
            }
            else
            {
                PlayReleaseScaleAnimation();
            }
            if (onComplete is null)
            {
                PlayVisibilityAnimation(false, OnRetractCompleted);
                return;
            }

            PlayVisibilityAnimation(false, () =>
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
#if GODOT
            if (state && _control.ProcessMode == Node.ProcessModeEnum.Disabled)
            {
                _control.ProcessMode = Node.ProcessModeEnum.Inherit;
            }
            _control.Visible = state;
#else
            gameObject.layer = state ? MajEnv.DEFAULT_LAYER : MajEnv.HIDDEN_LAYER;
#endif
        }

        /// <summary>Traverses the same easing curves in either direction from the current position.</summary>
        /// <param name="show">Whether to extend and fade in.</param>
        /// <param name="onComplete">The callback for a completed, uninterrupted transition.</param>
        private void PlayVisibilityAnimation(bool show, Action? onComplete = null)
        {
            _visibilityMotion.TryCancel();
            var target = show ? 1f : 0f;
            var duration = _animationDuration * Mathf.Abs(target - _visibility);
            if (duration <= 0f)
            {
                ApplyVisibility(target);
                onComplete?.Invoke();
                return;
            }

#if GODOT
            _visibilityMotion = Animate(_visibility, target, duration, ApplyVisibility, onComplete, false);
#else
            var builder = LMotion.Create(_visibility, target, duration);
            if (onComplete is not null)
            {
                builder = builder.WithOnComplete(onComplete);
            }
            _visibilityMotion = builder.Bind(this, static (value, button) => button.ApplyVisibility(value));
#endif
        }

        /// <summary>Fades the whole button smoothly even when the scale easing overshoots.</summary>
        /// <param name="progress">The linear visibility from zero to one.</param>
        private void ApplyVisibility(float progress)
        {
            _visibility = progress;
#if GODOT
            var tint = _control.Modulate;
            tint.A = _shownAlpha * Mathf.SmoothStep(0f, 1f, progress);
            _control.Modulate = tint;
#else
            if (_canvasGroup != null)
            {
                _canvasGroup.alpha = Mathf.SmoothStep(0f, _shownAlpha, progress);
            }
#endif
            ApplyScale();
        }

        /// <summary>Combines the current press feedback with the extend or retract transition.</summary>
        private void ApplyScale()
        {
#if GODOT
            var progress = 1f - (1f - _visibility) * (1f - _visibility);
            _control.Scale = Vector2.One * Mathf.Lerp(_collapsedScale, _feedbackScale, progress);
#else
            var progress = EaseUtility.Evaluate(_visibility, _easeType);
            transform.localScale = Vector3.one * Mathf.LerpUnclamped(_collapsedScale, _feedbackScale, progress);
#endif
        }

        /// <summary>Starts the press animation, optionally releasing the button when it finishes.</summary>
        /// <param name="autoRelease">Whether the button releases itself after the press.</param>
        private void PlayPressScaleAnimation(bool autoRelease)
        {
            PlayFeedbackAnimation(_pressedScale, autoRelease ? PlayReleaseScaleAnimation : null);
        }

        /// <summary>Restores the released scale without interrupting a fade.</summary>
        private void PlayReleaseScaleAnimation()
        {
            PlayFeedbackAnimation(_releasedScale, null);
        }

        /// <summary>Animates press feedback independently of visibility.</summary>
        /// <param name="target">The target scale at full visibility.</param>
        /// <param name="onComplete">The optional release callback after a click.</param>
        private void PlayFeedbackAnimation(float target, Action? onComplete)
        {
            CancelScaleMotion();
            if (_animationDuration <= 0f)
            {
                _feedbackScale = target;
                ApplyScale();
                onComplete?.Invoke();
                return;
            }

#if GODOT
            _scaleMotion = Animate(_feedbackScale, target, _animationDuration, ApplyFeedback, onComplete);
#else
            var builder = LMotion.Create(_feedbackScale, target, _animationDuration).WithEase(_easeType);
            if (onComplete is not null)
            {
                builder = builder.WithOnComplete(onComplete);
            }
            _scaleMotion = builder.Bind(this, static (value, button) =>
            {
                button._feedbackScale = value;
                button.ApplyScale();
            });
#endif
        }

#if GODOT
        /// <summary>Runs the corresponding source motion on its bound Godot node.</summary>
        /// <param name="from">Current visual value.</param>
        /// <param name="to">Target visual value.</param>
        /// <param name="duration">Motion time in seconds.</param>
        /// <param name="apply">Setter for the animated property.</param>
        /// <param name="complete">Runs after an uninterrupted motion.</param>
        /// <param name="ease">Applies the original OutQuad transition when the setter does not ease internally.</param>
        /// <returns>The node-owned tween to cancel on a competing transition.</returns>
        private Tween Animate(float from, float to, float duration, Action<float> apply, Action? complete = null, bool ease = true)
        {
            var motion = _control.CreateTween();
            var values = motion.TweenMethod(Callable.From(apply), from, to, duration);
            if (ease)
            {
                values.SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
            }
            if (complete != null)
            {
                motion.TweenCallback(Callable.From(complete));
            }
            return motion;
        }

        /// <summary>Composes source feedback and visibility without changing the anchors.</summary>
        /// <param name="scale">Feedback scale at full visibility.</param>
        private void ApplyFeedback(float scale)
        {
            _feedbackScale = scale;
            ApplyScale();
        }

        /// <summary>Advances the radial progress and its original color interpolation.</summary>
        /// <param name="value">Animated completion fraction.</param>
        private void UpdateCircle(float value)
        {
            _holdCircle!.fillAmount = value;
            _holdCircle.color = _startColor.Lerp(_endColor, value);
        }

        /// <summary>Fades the completed circle independently from the button.</summary>
        /// <param name="alpha">Current fill opacity.</param>
        private void FadeCircle(float alpha)
        {
            var tint = _endColor;
            tint.A = alpha;
            _holdCircle!.color = tint;
        }

        /// <summary>Disarms this binding when the scene is unloaded.</summary>
        public void Dispose()
        {
            _inputBinding?.Cancel();
            _observedAction = null;
            _holdMotion.TryCancel();
            _visibilityMotion.TryCancel();
            CancelScaleMotion();
        }
#endif

#if UNITY_EDITOR
        /// <summary>Whether the enabled/disabled preview is still advancing its state transitions.</summary>
        private bool _isEnabledDisabledPreviewRunning;
        /// <summary>The number of state transitions that remain in the enabled/disabled preview.</summary>
        private int _previewTransitionsRemaining;

        /// <summary>Starts each preview from a known endpoint without adding components in Edit Mode.</summary>
        /// <param name="shown">Whether to start fully shown.</param>
        private void PreparePreview(bool shown)
        {
            CancelScaleMotion();
            _visibilityMotion.TryCancel();
            _feedbackScale = _releasedScale;
            ApplyVisibility(shown ? 1f : 0f);
        }

        /// <summary>Previews the press and release cycle without changing the shown state.</summary>
        public void PlayClickAnimationPreview()
        {
            PreparePreview(true);
            PlayPressScaleAnimation(true);
        }

        /// <summary>Previews the extend animation without changing the shown state.</summary>
        public void PlayExtendAnimationPreview()
        {
            PreparePreview(false);
            PlayVisibilityAnimation(true);
        }

        /// <summary>Previews the retract animation without changing the shown state.</summary>
        public void PlayRetractAnimationPreview()
        {
            PreparePreview(true);
            PlayVisibilityAnimation(false);
        }

        /// <summary>
        /// Previews the switch between the enabled and the disabled state: the button starts enabled, retracts to the
        /// disabled state and extends back to the enabled state, changing its layer the same way
        /// <see cref="SetActive(bool)"/> does.
        /// </summary>
        public void PlayEnabledDisabledAnimationPreview()
        {
            PreparePreview(true);
            ApplyShownState(true);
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
            PreparePreview(Active);
            StopEnabledDisabledPreview();
            transform.localScale = restoreScale;
        }

        /// <summary>Stops a running preview and restores its scale, shown state and layer.</summary>
        /// <param name="restoreScale">The local scale to restore.</param>
        /// <param name="restoreActive">The shown state to restore.</param>
        /// <param name="restoreLayer">The layer to restore.</param>
        public void StopAnimationPreview(Vector3 restoreScale, bool restoreActive, int restoreLayer)
        {
            ApplyShownState(restoreActive);
            gameObject.layer = restoreLayer;
            StopAnimationPreview(restoreScale);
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
