using MajdataPlay.Utils;
using System.Runtime.CompilerServices;
#if GODOT
using Godot;
using MajdataPlay.Settings;
#else
using UnityEngine;
#endif
#nullable enable
namespace MajdataPlay.Scenes.Game
{
#if GODOT
    /// <summary>Applies the original classic outline and animator samples to the converted note canvas.</summary>
    internal sealed class OutlineLoader
    {
        /// <summary>Unmodified sprite referenced by the animator in the source scene.</summary>
        private readonly Texture2D _flash;

        /// <summary>Original center and size in world units.</summary>
        private readonly Rect2 _bounds;

        /// <summary>Exported sprite rotation in radians.</summary>
        private readonly float _angle;

        /// <summary>Sprite color before the controller animates its alpha.</summary>
        private readonly Color _tint;

        /// <summary>Unity clip sample frequency.</summary>
        private readonly float _rate;

        /// <summary>Per-frame opacity evaluated by the source animation system.</summary>
        private readonly float[] _alpha;

        /// <summary>Current playback origin, or null when the animation is idle.</summary>
        private double? _trigger;

        /// <summary>Gets the selected ring color in the active mode.</summary>
        internal Color RingColor { get; private set; } = Colors.White;

        /// <summary>Reads the converted scene's original outline effect.</summary>
        /// <param name="outline">The exported OutlineLoader node.</param>
        internal OutlineLoader(Node outline)
        {
            _flash = outline.GetMeta("ring_texture").As<Texture2D>();
            _tint = outline.GetMeta("ring_tint").AsColor();
            _rate = outline.GetMeta("ring_rate").AsSingle();
            _alpha = outline.GetMeta("ring_alpha").AsFloat32Array();
            _angle = outline.GetMeta("ring_angle").AsSingle();
            var center = outline.GetMeta("ring_center").AsVector2();
            var size = outline.GetMeta("ring_size").AsVector2();
            _bounds = new Rect2(center - size / 2, size);
        }

        /// <summary>Samples the original opacity curve without advancing the audio position.</summary>
        /// <param name="canvas">Drawing layer shared by the outline and the slide tracks.</param>
        /// <param name="pixelsPerUnit">The same pixel scale as the note sprites.</param>
        internal void Draw(CanvasItem canvas, float pixelsPerUnit)
        {
            if (_trigger is not double trigger)
            {
                return;
            }
            var position = (float)(MajTimeline.UnscaledTime.TotalSeconds - trigger) * _rate;
            var frame = Mathf.FloorToInt(position);
            if (frame >= _alpha.Length - 1)
            {
                _trigger = null;
                return;
            }
            if (frame < 0)
            {
                return;
            }
            var alpha = Mathf.Lerp(_alpha[frame], _alpha[frame + 1], position - frame);
            canvas.DrawSetTransform(_bounds.GetCenter() * pixelsPerUnit, _angle, Vector2.One * pixelsPerUnit);
            canvas.DrawTextureRect(_flash, new Rect2(-_bounds.Size / 2, _bounds.Size), false, new Color(_tint, alpha));
        }
#else
    public class OutlineLoader : MonoBehaviour
    {
        [SerializeField]
        private Animator _effectAnim;

#endif
        private bool _isClassicMode = false;
        private bool _effectAvailable = false;
#if GODOT
        /// <summary>Rebinds difficulty and skin after the host installs a song.</summary>
        internal void Start()
        {
            RingColor = Colors.White;
            _trigger = null;
            _effectAvailable = false;
            _isClassicMode = MajEnv.UserSettings.Judge.Mode == JudgeModeOption.Classic;
#else
        private GameManager _gameManager;
        private SpriteRenderer _renderer;
        /// <summary>The game play manager, or <see langword="null"/> in scenes without one such as the view and slide test scenes.</summary>
        private GamePlayManager? _gpManager;
        private readonly int OUTLINE_ANIM_HASH = Animator.StringToHash("play");
        void Awake()
        {
            Majdata<OutlineLoader>.Instance = this;
        }
        void Start()
        {
            _gameManager = MajInstances.GameManager;
            _gpManager = Majdata<GamePlayManager>.Instance;
            _renderer = GetComponent<SpriteRenderer>();
            _renderer.sprite = MajInstances.SkinManager.SelectedSkin.Outline;
            _isClassicMode = _gpManager?.IsClassicMode ?? false;
#endif
            if(MajEnv.Mode != RunningMode.View)
            {
                _effectAvailable = MajInstances.SkinManager.SelectedSkin.IsOutlineAvailable && _isClassicMode;
            }
            if (_effectAvailable)
            {
                SetColor();
            }
#if !GODOT
            else
            {
                _effectAnim.gameObject.SetActive(false);
            }
#endif
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Play()
        {
            if (!_effectAvailable)
            {
                return;
            }
#if GODOT
            _trigger = MajTimeline.UnscaledTime.TotalSeconds;
#else
            _effectAnim.SetTrigger(OUTLINE_ANIM_HASH);
#endif
        }
#if !GODOT
        void OnDestroy()
        {
            Majdata<OutlineLoader>.Free();
        }
#endif
        void SetColor()
        {
#if GODOT
            var outlineColor = Colors.White;
#else
            var outlineColor = Color.white;
#endif
            var listConfig = MajEnv.RuntimeConfig.List;
            switch(listConfig.SelectedDiff)
            {
                case ChartLevel.Easy:
                    outlineColor = CreateColor(32, 63, 255);
                    break;
                case ChartLevel.Basic:
                    outlineColor = CreateColor(75, 250, 65);
                    break;
                case ChartLevel.Advance:
                    outlineColor = CreateColor(249, 230, 65);
                    break;
                case ChartLevel.Expert:
                    outlineColor = CreateColor(255, 0, 0);
                    break;
                case ChartLevel.Master:
                case ChartLevel.ReMaster:
                    outlineColor = CreateColor(119, 0, 255);
                    break;
                case ChartLevel.UTAGE:
                    outlineColor = CreateColor(255, 169, 218);
                    break;
            }
#if GODOT
            RingColor = outlineColor;
#else
            _renderer.color = outlineColor;
#endif
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        Color CreateColor(int r,int g,int b,int a)
        {
            return new Color(r / 255f, g / 255f, b / 255f, a / 255f);
        }
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        Color CreateColor(int r, int g, int b)
        {
            return CreateColor(r, g, b, 255);
        }
    }
}