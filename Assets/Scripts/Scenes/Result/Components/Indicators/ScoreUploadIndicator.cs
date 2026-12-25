using LitMotion;
using TMPro;
using Unity.VectorGraphics;
using UnityEngine;
using UnityEngine.Serialization;

#nullable enable
namespace MajdataPlay.Scenes.Result.Components.Indicators
{
    /// <summary>Displays the progress and outcome of an online score submission.</summary>
    public class ScoreUploadIndicator : MonoBehaviour
    {
        /// <summary>Cloud icon that pulses during submission.</summary>
        [SerializeField]
        [FormerlySerializedAs("uploadingIconDisplayer")]
        private SVGImage _uploadingIconDisplayer = null!;

        /// <summary>Checked cloud shown after a successful upload.</summary>
        [SerializeField]
        [FormerlySerializedAs("successIconDisplayer")]
        private SVGImage _successIconDisplayer = null!;

        /// <summary>Warning icon shown when submission fails.</summary>
        [SerializeField]
        [FormerlySerializedAs("errorIconDisplayer")]
        private SVGImage _errorIconDisplayer = null!;

        /// <summary>Localized submission status beside the icon.</summary>
        [SerializeField]
        [FormerlySerializedAs("textDisplayer")]
        private TextMeshProUGUI _textDisplayer = null!;

        /// <summary>Looping opacity animation owned by this indicator.</summary>
        private MotionHandle _iconAnimHandle;

        /// <summary>Starts pulsing the upload icon while the request is in flight.</summary>
        public void SetUploading()
        {
            ShowIcon(_uploadingIconDisplayer);
            _iconAnimHandle = LMotion.Create(0f, 1f, 0.8f)
                                     .WithEase(Ease.InOutSine)
                                     .WithLoops(-1, LoopType.Yoyo)
                                     .Bind(x =>
                                     {
                                         _uploadingIconDisplayer.color = new Color(0.3098039f, 0.2470588f, 0.2156863f, x);
                                     });
        }

        private void OnDestroy()
        {
            _iconAnimHandle.TryCancel();
        }

        /// <summary>Updates the status message without interrupting the indicator rotation.</summary>
        /// <param name="text">The localized message to display.</param>
        public void SetText(string text)
        {
            _textDisplayer.text = text;
        }

        /// <summary>Shows that the server accepted the score.</summary>
        public void SetSuccess()
        {
            ShowIcon(_successIconDisplayer);
        }

        /// <summary>Shows that the upload failed.</summary>
        public void SetError()
        {
            ShowIcon(_errorIconDisplayer);
        }

        /// <summary>Enters the rotation only once a submission has a status to display.</summary>
        /// <param name="icon">The icon representing the new state.</param>
        private void ShowIcon(SVGImage icon)
        {
            _iconAnimHandle.TryCancel();
            _uploadingIconDisplayer.gameObject.SetActive(icon == _uploadingIconDisplayer);
            _successIconDisplayer.gameObject.SetActive(icon == _successIconDisplayer);
            _errorIconDisplayer.gameObject.SetActive(icon == _errorIconDisplayer);
            gameObject.SetActive(true);
        }
    }
}
