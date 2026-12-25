using Cysharp.Text;
using Cysharp.Threading.Tasks;
using MajdataPlay.Diagnostics;
using MajdataPlay.i18n;
#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
using System.Threading.Tasks;
#else
using MajdataPlay.Rendering;
using TMPro;
#endif
using MajdataPlay.Settings;
using System;

#nullable enable
namespace MajdataPlay
{
#if GODOT
    /// <summary>Binds the original timing and version display to the converted global canvas label.</summary>
    internal sealed class RuntimeInfoDisplayer : IDisposable
#else
    internal sealed class RuntimeInfoDisplayer : MajComponent
#endif
    {
        const string NEW_VERSION_AVAILABLE_I18N_KEY = "MAJTEXT_NEW_VERSION_AVAILABLE";
        const float REFRESH_INTERVAL_SECONDS = 1f;

        /// <summary>Places the diagnostics text after every scene UI material, including transition overlays (4000).</summary>
        private const int FrontQueue = 4500;

        readonly FrameTimingDiagnostics _frameTimingDiagnostics = new();
        FPSMonitor _fpsMonitor = null!;
#if GODOT
        /// <summary>The converted label retained across scene changes.</summary>
        private readonly SceneText _textDisplayer;

        /// <summary>The asynchronous version check, observed from the main thread.</summary>
        private Task<bool>? _versionCheck;
#else
        TextMeshProUGUI _textDisplayer = null!;
#endif
        SystemSetting _setting = null!;

        string _versionText = string.Empty;
        string _newVersionAvailableText = string.Empty;
        bool _hasNewVersionAvailable;
        float _refreshTimer = REFRESH_INTERVAL_SECONDS;
        TimeSpan _lastUpdateTiming = TimeSpan.Zero;

#if GODOT
        /// <summary>Attaches the source monitors without changing the label's exported rectangle.</summary>
        /// <param name="label">The runtime information label in the Init scene's secondary display.</param>
        internal RuntimeInfoDisplayer(Label label)
        {
            _fpsMonitor = new FPSMonitor();
            _textDisplayer = new SceneText(label);
            label.ZAsRelative = false;
            label.ZIndex = (int)RenderingServer.CanvasItemZMax;
            label.Text = string.Empty;
            _lastUpdateTiming = MajTimeline.UnscaledTime;
            Localization.OnLanguageChanged += OnLanguageChanged;
            Init();
        }

        /// <summary>Releases frame measurement resources and the localization event subscription.</summary>
        public void Dispose()
        {
            _frameTimingDiagnostics.Reset();
            Localization.OnLanguageChanged -= OnLanguageChanged;
        }
#else
        protected override void Awake()
        {
            base.Awake();
            Majdata<RuntimeInfoDisplayer>.SetAsSingleton(this);
            _fpsMonitor = GetComponent<FPSMonitor>();
            _textDisplayer = GetComponent<TextMeshProUGUI>();
            // 诊断文字必须压在所有场景 UI 之上；只改 TMP 的实例材质，不碰共享字体材质。
            _textDisplayer.fontMaterial.renderQueue = FrontQueue;
            _textDisplayer.SetMaterialDirty();
            _textDisplayer.enabled = false;
            _lastUpdateTiming = MajTimeline.UnscaledTime;
            Localization.OnLanguageChanged += OnLanguageChanged;
            enabled = false;
        }

        void OnDestroy()
        {
            Localization.OnLanguageChanged -= OnLanguageChanged;
            if (ReferenceEquals(Majdata<RuntimeInfoDisplayer>.Instance, this))
            {
                Majdata<RuntimeInfoDisplayer>.Free();
            }
        }

#endif
        internal void Init()
        {
            _setting = MajEnv.SystemSettings;
            _versionText = MajInstances.GameVersion.ToString();
#if GODOT
            _textDisplayer.gameObject.Visible = _setting.Rendering.DisplayRuntimeInfo;
            if (PlayerSession.Instance.DataDirectory == "user://")
            {
                _versionCheck = VersionChecker.IsNewVersionAvailableAsync().AsTask();
            }
#else
            _textDisplayer.enabled = _setting.Rendering.DisplayRuntimeInfo;
            enabled = true;
            CheckForUpdateAsync().Forget();
#endif
        }

#if GODOT
        /// <summary>Samples one Godot frame and applies completed version checks on the main thread.</summary>
        internal void LateUpdate()
        {
            _fpsMonitor.LateUpdate();
            _textDisplayer.gameObject.Visible = _setting.Rendering.DisplayRuntimeInfo;
            if (_versionCheck is { IsCompleted: true } check)
            {
                _versionCheck = null;
                if (check.Exception != null)
                {
                    MajDebug.LogException(check.Exception.GetBaseException());
                }
                else if (check.IsCompletedSuccessfully && check.Result)
                {
                    _hasNewVersionAvailable = true;
                    _newVersionAvailableText = NEW_VERSION_AVAILABLE_I18N_KEY.i18n();
                    _refreshTimer = 0;
                }
            }
#else
        void LateUpdate()
        {
            _textDisplayer.enabled = _setting.Rendering.DisplayRuntimeInfo;
#endif

            var currentTime = MajTimeline.UnscaledTime;
            var delta = currentTime - _lastUpdateTiming;
            _lastUpdateTiming = currentTime;
            TickFrameTimingDiagnostics(currentTime);
            if (_refreshTimer > 0)
            {
                _refreshTimer -= (float)delta.TotalSeconds;
                return;
            }

            RefreshText();
            _refreshTimer = REFRESH_INTERVAL_SECONDS;
        }

        void RefreshText()
        {
            var averageFPS = _fpsMonitor.AverageFPS;
            using var sb = ZString.CreateStringBuilder(true);
            sb.AppendFormat("FPS <mspace=0.62em>{0,7:F2}</mspace>   1% ", averageFPS);
            if (_fpsMonitor.TryGetOnePercentLowFPS(out var onePercentLowFPS))
            {
                sb.AppendFormat("<mspace=0.62em>{0,7:F2}</mspace>", onePercentLowFPS);
            }
            else
            {
                sb.Append("<mspace=0.62em>  --.--</mspace>");
            }

            sb.Append("   Ver. ");
            sb.Append(_versionText);
            if (_hasNewVersionAvailable)
            {
                sb.Append("   (");
                sb.Append(_newVersionAvailableText);
                sb.Append(')');
            }

            if (_setting.Debug.FrameTimingDiagnostics)
            {
                sb.Append('\n');
                sb.Append(_frameTimingDiagnostics.OverlaySummary);
            }

#if GODOT
            _textDisplayer.SetFormatted(sb.ToString());
#else
            var text = sb.AsArraySegment();
            _textDisplayer.SetCharArray(text.Array, text.Offset, text.Count);
#endif
        }

        /// <summary>Captures frame timings while the diagnostics option is on and discards them when it is turned off.</summary>
        /// <param name="currentTime">The current unscaled time.</param>
        void TickFrameTimingDiagnostics(TimeSpan currentTime)
        {
            if (!_setting.Debug.FrameTimingDiagnostics)
            {
                _frameTimingDiagnostics.Reset();
                return;
            }

#if GODOT
            _frameTimingDiagnostics.Tick(currentTime, _textDisplayer.gameObject.GetViewport().GetViewportRid());
#else
            _frameTimingDiagnostics.Tick(currentTime, VulkanLowLatencyVSync.LastWaitMilliseconds);
#endif
        }

        void OnLanguageChanged(object? sender, Language language)
        {
            if (!_hasNewVersionAvailable)
            {
                return;
            }

            _newVersionAvailableText = NEW_VERSION_AVAILABLE_I18N_KEY.i18n();
            _refreshTimer = 0;
        }

#if !GODOT
        async UniTaskVoid CheckForUpdateAsync()
        {
            if (!await VersionChecker.IsNewVersionAvailableAsync())
            {
                return;
            }

            await UniTask.SwitchToMainThread();
            _hasNewVersionAvailable = true;
            _newVersionAvailableText = NEW_VERSION_AVAILABLE_I18N_KEY.i18n();
            _refreshTimer = 0;
        }
#endif
    }
}
