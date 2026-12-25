using LitMotion;
using TMPro;
using Unity.VectorGraphics;
using UnityEngine;
using UnityEngine.Serialization;

#nullable enable
namespace MajdataPlay.Scenes.Result.Components.Indicators
{
    /// <summary>Displays the elapsed time and outcome of saving a built-in recording.</summary>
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

        /// <summary>Localized timer template retained only while saving.</summary>
        private string? _timerFormat;

        /// <summary>Pulse animation for the pending save.</summary>
        private MotionHandle _iconAnimHandle;

        /// <summary>Starts the save indication or updates its timer without restarting the pulse.</summary>
        /// <param name="elapsedSeconds">Whole seconds since recording stopped.</param>
        internal void SetSaving(int elapsedSeconds)
        {
            if (_timerFormat == null)
            {
                _timerFormat = "MAJTEXT_SAVING_RECORDING".i18n() + " {0}s";
                _textDisplayer.textWrappingMode = TextWrappingModes.NoWrap;
                _savingIconDisplayer.color = _successIconDisplayer.color;
                _savingIconDisplayer.gameObject.SetActive(true);
                _successIconDisplayer.gameObject.SetActive(false);
                gameObject.SetActive(true);
                // Pulse the renderer without rebuilding the SVG mesh on every frame.
                _iconAnimHandle = LMotion.Create(1f, 0f, 0.8f)
                    .WithEase(Ease.InOutSine)
                    .WithLoops(-1, LoopType.Yoyo)
                    .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                    .Bind(_savingIconDisplayer.canvasRenderer, static (alpha, renderer) => renderer.SetAlpha(alpha));
            }
            _textDisplayer.SetText(_timerFormat, elapsedSeconds);
        }

        /// <summary>Replaces the timer with a persistent outcome, including saves that completed immediately.</summary>
        /// <param name="saved">Whether the recorder successfully published the output file.</param>
        internal void SetResult(bool saved)
        {
            _iconAnimHandle.TryCancel();
            _timerFormat = null;
            _textDisplayer.textWrappingMode = TextWrappingModes.Normal;
            _savingIconDisplayer.gameObject.SetActive(!saved);
            _successIconDisplayer.gameObject.SetActive(saved);
            gameObject.SetActive(true);
            if (saved)
            {
                _textDisplayer.text = "MAJTEXT_RECORDING_SAVED".i18n();
            }
            else
            {
                _savingIconDisplayer.canvasRenderer.SetAlpha(1f);
                _savingIconDisplayer.color = new Color32(255, 53, 0, 255);
                _textDisplayer.text = "MAJTEXT_RECORDING_SAVE_FAILED".i18n();
                var carousel = GetComponentInParent<ResultIndicatorCarousel>();
                if (carousel != null && TryGetComponent<CanvasGroup>(out var group))
                {
                    carousel.RequestTurn(group);
                }
            }
        }

        private void OnDestroy()
        {
            _iconAnimHandle.TryCancel();
        }
    }
}
