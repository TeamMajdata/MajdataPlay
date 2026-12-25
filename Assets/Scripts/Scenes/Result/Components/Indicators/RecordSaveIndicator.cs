#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
#else
using LitMotion;
using TMPro;
using Unity.VectorGraphics;
using UnityEngine;
using UnityEngine.Serialization;
#endif

#nullable enable
namespace MajdataPlay.Scenes.Result.Components.Indicators
{
    /// <summary>Displays the elapsed time and outcome of saving a built-in recording.</summary>
#if GODOT
    internal sealed class RecordSaveIndicator
    {
        /// <summary>The source CanvasGroup owning both save states.</summary>
        private readonly Control gameObject;

        /// <summary>Disk icon for pending and failed saves.</summary>
        private readonly SceneImage _savingIconDisplayer;

        /// <summary>Checked disk icon for successful saves.</summary>
        private readonly SceneImage _successIconDisplayer;

        /// <summary>Original status rectangle and typeface.</summary>
        private readonly Label _textDisplayer;

        /// <summary>Parent carousel used when failure needs the next turn.</summary>
        private readonly ResultIndicatorCarousel _carousel;

        /// <summary>Per-indicator opacity pulse owned by the source control.</summary>
        private Tween? _iconAnimHandle;

        /// <summary>Binds the source record group to the converted icons.</summary>
        /// <param name="root">The exported RecordSave control.</param>
        /// <param name="carousel">The carousel owning this control's opacity.</param>
        internal RecordSaveIndicator(Control root, ResultIndicatorCarousel carousel)
        {
            gameObject = root;
            _carousel = carousel;
            _savingIconDisplayer = new SceneImage(root.GetNode<TextureRect>("Icons/Saving"));
            _successIconDisplayer = new SceneImage(root.GetNode<TextureRect>("Icons/Success"));
            _textDisplayer = root.GetNode<Label>("Text");
            root.TreeExiting += OnDestroy;
        }
#else
    public sealed class RecordSaveIndicator : MonoBehaviour
    {
        /// <summary>Disk icon that pulses while saving and turns red on failure.</summary>
        [SerializeField]
        [FormerlySerializedAs("SavingIconDisplayer")]
        private SVGImage _savingIconDisplayer = null!;

        /// <summary>Checked disk shown after the recording has been written.</summary>
        [SerializeField]
        [FormerlySerializedAs("SuccessIconDisplayer")]
        private SVGImage _successIconDisplayer = null!;

        /// <summary>Localized recording status beside the icon.</summary>
        [SerializeField]
        [FormerlySerializedAs("TextDisplayer")]
        private TextMeshProUGUI _textDisplayer = null!;

#endif
        /// <summary>Localized timer template retained only while saving.</summary>
        private string? _timerFormat;

#if !GODOT
        /// <summary>Pulse animation for the pending save.</summary>
        private MotionHandle _iconAnimHandle;

#endif
        /// <summary>Starts the save indication or updates its timer without restarting the pulse.</summary>
        /// <param name="elapsedSeconds">Whole seconds since recording stopped.</param>
        internal void SetSaving(int elapsedSeconds)
        {
            if (_timerFormat == null)
            {
                _timerFormat = "MAJTEXT_SAVING_RECORDING".i18n() + " {0}s";
#if GODOT
                _textDisplayer.AutowrapMode = TextServer.AutowrapMode.Off;
#else
                _textDisplayer.textWrappingMode = TextWrappingModes.NoWrap;
#endif
                _savingIconDisplayer.color = _successIconDisplayer.color;
                _savingIconDisplayer.gameObject.SetActive(true);
                _successIconDisplayer.gameObject.SetActive(false);
                gameObject.SetActive(true);
                // Pulse the renderer without rebuilding the SVG mesh on every frame.
#if GODOT
                var disk = _savingIconDisplayer.gameObject;
                _iconAnimHandle = disk.CreateTween().SetIgnoreTimeScale().SetLoops()
                    .SetEase(Tween.EaseType.InOut).SetTrans(Tween.TransitionType.Sine);
                _iconAnimHandle.TweenProperty(disk, "modulate:a", 0f, 0.8).From(1f);
                _iconAnimHandle.TweenProperty(disk, "modulate:a", 1f, 0.8);
#else
                _iconAnimHandle = LMotion.Create(1f, 0f, 0.8f)
                    .WithEase(Ease.InOutSine)
                    .WithLoops(-1, LoopType.Yoyo)
                    .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                    .Bind(_savingIconDisplayer.canvasRenderer, static (alpha, renderer) => renderer.SetAlpha(alpha));
#endif
            }
#if GODOT
            _textDisplayer.Text = string.Format(_timerFormat, elapsedSeconds);
#else
            _textDisplayer.SetText(_timerFormat, elapsedSeconds);
#endif
        }

        /// <summary>Replaces the timer with a persistent outcome, including saves that completed immediately.</summary>
        /// <param name="saved">Whether the recorder successfully published the output file.</param>
        internal void SetResult(bool saved)
        {
            _iconAnimHandle.TryCancel();
            _timerFormat = null;
#if GODOT
            _textDisplayer.AutowrapMode = TextServer.AutowrapMode.WordSmart;
#else
            _textDisplayer.textWrappingMode = TextWrappingModes.Normal;
#endif
            _savingIconDisplayer.gameObject.SetActive(!saved);
            _successIconDisplayer.gameObject.SetActive(saved);
            gameObject.SetActive(true);
            if (saved)
            {
#if GODOT
                _textDisplayer.Text = "MAJTEXT_RECORDING_SAVED".i18n();
#else
                _textDisplayer.text = "MAJTEXT_RECORDING_SAVED".i18n();
#endif
            }
            else
            {
#if GODOT
                _savingIconDisplayer.gameObject.Modulate = Colors.White;
                _savingIconDisplayer.color = Color.Color8(255, 53, 0, 255);
                _textDisplayer.Text = "MAJTEXT_RECORDING_SAVE_FAILED".i18n();
                _carousel.RequestTurn(gameObject);
#else
                _savingIconDisplayer.canvasRenderer.SetAlpha(1f);
                _savingIconDisplayer.color = new Color32(255, 53, 0, 255);
                _textDisplayer.text = "MAJTEXT_RECORDING_SAVE_FAILED".i18n();
                var carousel = GetComponentInParent<ResultIndicatorCarousel>();
                if (carousel != null && TryGetComponent<CanvasGroup>(out var group))
                {
                    carousel.RequestTurn(group);
                }
#endif
            }
        }

        private void OnDestroy()
        {
            _iconAnimHandle.TryCancel();
        }
    }
}
