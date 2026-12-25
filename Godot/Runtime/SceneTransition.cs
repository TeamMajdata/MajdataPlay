#nullable enable
using Godot;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Maps SceneSwitcher's LitMotion tracks to the persistent Init canvas and its converted shader.</summary>
    internal sealed class SceneTransition
    {
        /// <summary>The overlay originally serialized below GlobalCanvas.</summary>
        private readonly Control _canvas;

        /// <summary>The surface of the triangle curtain.</summary>
        private readonly TextureRect _main;

        /// <summary>The top-screen image that fades on a delayed track.</summary>
        private readonly TextureRect _overlay;

        /// <summary>The upper background below the scenes, whose picture and tint follow the overlay.</summary>
        private readonly TextureRect _sub;

        /// <summary>The rotating decoration below the main mask.</summary>
        private readonly TextureRect _spinner;

        /// <summary>The message shown while a scene is covered.</summary>
        private readonly Label _message;

        /// <summary>The original triangular transition material.</summary>
        private readonly ShaderMaterial _material;

        /// <summary>Duration of the open and close tracks, respectively.</summary>
        private readonly Vector2 _duration;

        /// <summary>Initial closing and final opening image scales.</summary>
        private readonly Vector2 _scales;

        /// <summary>Delay before the upper image starts fading.</summary>
        private readonly float _overlayDelay;

        /// <summary>Length of the loading message opacity track.</summary>
        private readonly float _messageDuration;

        /// <summary>Clamped width of the triangle fade in units of the mask progress.</summary>
        private readonly float _triangleFadeSpan;

        /// <summary>Gets the button-ring color of a covered scene.</summary>
        internal Color LoadingLight { get; }

        /// <summary>Gets whether the last requested motion covers the scene.</summary>
        internal bool IsClosing => _closing;

        /// <summary>Gets whether the radial transition still covers the outermost row of triangles.</summary>
        internal bool IsOuterRingCovered => _progress > _triangleFadeSpan;

        /// <summary>Original scene-load grace period in milliseconds.</summary>
        internal int RevealDelay { get; }

        /// <summary>Gets whether the incoming scene is still covered or being revealed.</summary>
        internal bool IsActive => _closing || _completion != null;

        /// <summary>Keeps the mask and edge bars of the canvas after a reveal, as DontDestroyOnLoad does in the player.</summary>
        internal bool KeepsMasks { get; set; } = true;

        /// <summary>Current shader coverage, also retained when a motion reverses.</summary>
        private float _progress;

        /// <summary>Direction of the active motion.</summary>
        private bool _closing;

        /// <summary>Parallel Godot animation tracks, stopped together on reversal.</summary>
        private Tween? _motion;

        /// <summary>Completes the waiters for a running or interrupted motion.</summary>
        private TaskCompletionSource? _completion;

        /// <summary>Resolves the source controls and applies SceneSwitcher's serialized parameters.</summary>
        /// <param name="root">The converted Init scene before its global canvas is retained.</param>
        internal SceneTransition(Node root)
        {
            _canvas = root.GetNode<Control>("GlobalCanvas");
            _main = _canvas.GetNode<TextureRect>("Main_Display/Image/Image");
            _overlay = _canvas.GetNode<TextureRect>("Sub_Display/OverlayBG");
            _sub = root.GetNode<TextureRect>("Canvas_Background/Sub_Display/BG");
            _message = _canvas.GetNode<Label>("Main_Display/Text (TMP)");
            _spinner = _canvas.GetNode<TextureRect>("Main_Display/Image/LoadingPrefab");
            _material = (ShaderMaterial)_main.Material;
            // The default splash is reserved artwork. The source does not use the splash of a skin either.
            _main.Texture = SceneSprites.Black;
            _main.GetParent<Control>().Size = Vector2.One * root.GetMeta("coveredMaskSize").AsSingle();
            _material.SetShaderParameter("_MajSceneTriangleColumns", Mathf.Clamp(root.GetMeta("triangleColumns").AsSingle(), 6f, 24f));
            _triangleFadeSpan = Mathf.Clamp(root.GetMeta("triangleFadeSpan").AsSingle(), 0.2f, 0.4f);
            _material.SetShaderParameter("_MajSceneTriangleFadeSpan", _triangleFadeSpan);
            _material.SetShaderParameter("_MajSceneTriangleGridRotation", root.GetMeta("triangleGridRotation").AsSingle());
            _material.SetShaderParameter("_MajSceneTriangleSpinDegrees", root.GetMeta("triangleSpinDegrees").AsSingle());
            _duration = new Vector2(root.GetMeta("openDuration").AsSingle(), root.GetMeta("closeDuration").AsSingle());
            _scales = new Vector2(root.GetMeta("CLOSE_CONTENT_START_SCALE").AsSingle(), root.GetMeta("OPEN_CONTENT_END_SCALE").AsSingle());
            _overlayDelay = root.GetMeta("OVERLAY_IMAGE_DELAY_SEC").AsSingle();
            _messageDuration = root.GetMeta("LOADING_TEXT_FADE_DURATION_SEC").AsSingle();
            RevealDelay = root.GetMeta("AUTO_FADE_OUT_DELAY_MS").AsInt32();
            LoadingLight = root.GetMeta("loadingLightColor").AsColor();
            // UiTransitionOverlay draws these graphics after the opaque mask and edge bars of the same canvas.
            foreach (var graphic in new CanvasItem[] { _main.GetParent<Control>(), _overlay, _message })
            {
                graphic.ZAsRelative = false;
                graphic.ZIndex = (int)RenderingServer.CanvasItemZMax;
            }
            // The game boots fully open. GameManager plays the first close before it starts loading.
            _material.SetShaderParameter("_MajSceneTriangleClosing", 0f);
            Finish();
        }

        /// <summary>Refreshes both upper images before a scene switch, which darkens a skin without a picture for them.</summary>
        internal void UpdateBGSprite()
        {
            var sprite = MajInstances.SkinManager?.SelectedSkin?.SubDisplay;
            var tint = Colors.Black;
            if (sprite != null)
            {
                _overlay.Texture = sprite;
                _sub.Texture = sprite;
                tint = Colors.White;
            }
            _overlay.SelfModulate = new Color(tint, _overlay.SelfModulate.A);
            _sub.SelfModulate = tint;
        }

        /// <summary>Schedules the original close or reveal animations, sharing concurrent waits in one direction.</summary>
        /// <param name="closing">Whether to cover the outgoing scene.</param>
        /// <returns>A task that finishes when the motion completes or changes direction.</returns>
        internal Task PlayAsync(bool closing)
        {
            if (closing == _closing)
            {
                return _completion?.Task ?? Task.CompletedTask;
            }
            _motion?.Kill();
            _completion?.TrySetResult();
            _closing = closing;
            var target = closing ? 1f : 0f;
            _canvas.Show();
            _main.Show();
            _message.Show();
            _material.SetShaderParameter("_MajSceneTriangleClosing", target);
            if (closing && _progress <= 0.001f)
            {
                _main.Scale = Vector2.One * _scales.X;
            }
            if (Mathf.IsEqualApprox(_progress, target))
            {
                Finish();
                return Task.CompletedTask;
            }
            _completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var duration = closing ? _duration.Y : _duration.X;
            _motion = _canvas.CreateTween().SetParallel().SetTrans(Tween.TransitionType.Quint).SetEase(Tween.EaseType.Out);
            _motion.TweenMethod(Callable.From<float>(SetProgress), _progress, target, duration);
            _motion.TweenProperty(_overlay, "modulate:a", target, Mathf.Max(0.01f, duration - _overlayDelay)).SetDelay(_overlayDelay);
            _motion.TweenProperty(_main, "scale", Vector2.One * (closing ? 1f : _scales.Y), duration);
            var delay = closing ? Mathf.Max(0f, duration - _messageDuration) : 0f;
            _motion.TweenProperty(_message, "modulate:a", target, _messageDuration).SetDelay(delay);
            _motion.Finished += Finish;
            return _completion.Task;
        }

        /// <summary>Sets the shader and decoration alpha at the same point in the mask motion.</summary>
        /// <param name="progress">Interpolated coverage in the unit interval.</param>
        private void SetProgress(float progress)
        {
            _progress = Mathf.Clamp(progress, 0f, 1f);
            _material.SetShaderParameter("_MajSceneTransitionProgress", _progress);
            _spinner.Modulate = new Color(Colors.White, Mathf.SmoothStep(0f, 1f, _progress));
        }

        /// <summary>Applies SceneSwitcher's terminal state and releases any callers awaiting the transition.</summary>
        private void Finish()
        {
            var alpha = _closing ? 1f : 0f;
            SetProgress(alpha);
            _overlay.Modulate = new Color(Colors.White, alpha);
            _message.Modulate = new Color(Colors.White, alpha);
            _message.Visible = _closing;
            _main.Scale = Vector2.One * (_closing ? 1f : _scales.Y);
            _main.Visible = _closing;
            _canvas.Visible = _closing || KeepsMasks;
            _motion = null;
            _completion?.TrySetResult();
            _completion = null;
        }
    }
}
