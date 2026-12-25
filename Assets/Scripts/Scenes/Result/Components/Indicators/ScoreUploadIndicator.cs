#if GODOT
using Godot;
using SVGImage = MajdataPlay.GodotPlayer.SceneImage;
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
#if GODOT
    /// <summary>Displays score delivery progress using the converted Unity indicator controls.</summary>
    internal sealed class ScoreUploadIndicator
    {
        /// <summary>The source status group enabled when submission starts.</summary>
        private readonly Control gameObject;

        /// <summary>Original animated upload artwork.</summary>
        private readonly SceneImage _uploadingIconDisplayer;

        /// <summary>Accepted score icon.</summary>
        private readonly SceneImage _successIconDisplayer;

        /// <summary>Upload error icon.</summary>
        private readonly SceneImage _errorIconDisplayer;

        /// <summary>Existing localized status text.</summary>
        private readonly SceneText _textDisplayer;

        /// <summary>The repeating opacity animation belonging to this indicator.</summary>
        private Tween? _iconAnimHandle;

        /// <summary>Attaches the existing upload indicator to the current result canvas.</summary>
        /// <param name="root">Converted ScoreUpload panel.</param>
        internal ScoreUploadIndicator(Control root)
        {
            gameObject = root;
            var content = root.GetNode<Control>("Content");
            _textDisplayer = new SceneText(content.GetNode<Label>("Text"));
            _uploadingIconDisplayer = new SceneImage(content.GetNode<TextureRect>("Icons/Uploading"));
            _successIconDisplayer = new SceneImage(content.GetNode<TextureRect>("Icons/Success"));
            _errorIconDisplayer = new SceneImage(content.GetNode<TextureRect>("Icons/Error"));
            root.TreeExiting += OnDestroy;
            SetText(string.Empty);
        }
#else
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

#endif
        /// <summary>Starts pulsing the upload icon while the request is in flight.</summary>
        public void SetUploading()
        {
            ShowIcon(_uploadingIconDisplayer);
            const float Duration = 0.8f;
#if GODOT
            _iconAnimHandle = _uploadingIconDisplayer.gameObject.CreateTween()
                .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut).SetLoops();
            var fade = Callable.From<float>(SetUploadingAlpha);
            _iconAnimHandle.TweenMethod(fade, 0f, 1f, Duration);
            _iconAnimHandle.TweenMethod(fade, 1f, 0f, Duration);
#else
            _iconAnimHandle = LMotion.Create(0f, 1f, Duration)
                                     .WithEase(Ease.InOutSine)
                                     .WithLoops(-1, LoopType.Yoyo)
                                     .Bind(SetUploadingAlpha);
#endif
        }

        /// <summary>Applies one sample of the original upload tint.</summary>
        /// <param name="alpha">Opacity at the current point of the repeating fade.</param>
        private void SetUploadingAlpha(float alpha)
        {
            _uploadingIconDisplayer.color = new Color(0.3098039f, 0.2470588f, 0.2156863f, alpha);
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
