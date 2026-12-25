using Cysharp.Threading.Tasks;
#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
#else
using LitMotion;
#endif
using MajdataPlay.Buffers;
using MajdataPlay.Caches;
using MajdataPlay.Diagnostics;
using MajdataPlay.Scenes.List;
#if !GODOT
using MajdataPlay.Threading;
#endif
using MajdataPlay.Utils.ChartRadar;
using MajSimai;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
#if !GODOT
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

#endif
#nullable enable
namespace MajdataPlay
{
#if GODOT
    /// <summary>Runs the original radar selection, analysis and cache against the host UI.</summary>
    internal sealed class MajRadarDisplayer : IDisposable
    {
        /// <summary>Source panel holding the radar graph and its estimate.</summary>
        private readonly Control _panel;

        /// <summary>Canvas conversion of the source material.</summary>
        private readonly ShaderMaterial _material;

        /// <summary>The source color assigned to each dominant axis.</summary>
        private readonly Color[] _fills;

        /// <summary>The corresponding source outline palette.</summary>
        private readonly Color[] _outlines;

        /// <summary>Existing fitted constant label.</summary>
        private readonly Label _estimate;

        /// <summary>Original half-second score animation, cancelled with its difficulty.</summary>
        private Tween? _motion;

        /// <summary>Binds the exported axis colors, chart surface and fitted constant label.</summary>
        /// <param name="panel">The original MajRadar panel.</param>
        internal MajRadarDisplayer(Control panel)
        {
            _panel = panel;
            _estimate = _panel.GetNode<Label>("RadarEsti");
            _fills = _panel.GetMeta("radarFillColors").AsColorArray();
            _outlines = _panel.GetMeta("radarOutlineColors").AsColorArray();
            _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Runtime/MajRadar.gdshader") };
            _material.SetShaderParameter("_OutlineWidth", _panel.GetMeta("outlineWidth"));
            _panel.GetNode<Control>("Radar").Material = _material;
        }

        /// <summary>Releases per-panel material state and outstanding score motions.</summary>
        public void Dispose()
        {
            _motion.TryCancel();
            _material.Dispose();
        }
#else
    public class MajRadarDisplayer : MonoBehaviour
    {
        [SerializeField]
        [FormerlySerializedAs("MajRadarRawImage")]
        private RawImage _radarRawImage;

        [SerializeField]
        [FormerlySerializedAs("EstiText")]
        private TextMeshProUGUI _estiText;

        [SerializeField]
        [FormerlySerializedAs("RadarFillColors")]
        private Color[] _radarFillColors = new Color[6];

        [SerializeField]
        [FormerlySerializedAs("RadarOutlineColors")]
        private Color[] _radarOutlineColors = new Color[6];

        private Material _radarMaterial;
        private readonly MotionHandle[] _scoreHandles = new MotionHandle[6];
        private MotionHandle _fillColorHandle;
        private MotionHandle _outlineColorHandle;
        private MotionHandle _estiHandle;
#endif
        private float _loadTimer = 0f;
        private float _loadDelayTimer = 0f;

        private ISongDetail? _currentSongDetail;
        private ChartLevel _currentLevel;
        private Task<SimaiFile>? _maidataLoadTask;
        private CancellationToken _cancellationToken = default;

        private const float LoadDebounceIntervalSec = 0.4f;

#if !GODOT
        private void Awake()
        {
            _radarMaterial = (_radarRawImage.material = new(_radarRawImage.material));
        }

#endif
        /// <summary>Observes a single analysis and shares its completion with the scene transition.</summary>
        /// <param name="chart">The chart selected after the debounce interval.</param>
        /// <param name="token">Cancels analysis when the selection changes.</param>
        /// <returns>A task that finishes after the result or failure has been handled.</returns>
        internal async Task AnalyzeSelectionAsync(SimaiChart chart, CancellationToken token)
        {
            try
            {
                await AnalyzeAsync(chart, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // The previous selection no longer needs a radar.
            }
            catch (Exception error)
            {
                MajDebug.LogException(error);
            }
        }

        /// <summary>Loads the cached or computed scores and updates the active radar.</summary>
        /// <param name="simaiChart">The chart to analyze.</param>
        /// <param name="cts">Cancels work for obsolete selections.</param>
        /// <returns>The pending radar update.</returns>
        private async UniTask AnalyzeAsync(SimaiChart simaiChart, CancellationToken cts)
        {
            var cache = default(CachedRadarAnalyzeResult);
            var result = default(ChartRadarSnapshot?);
            if (Cache.MaidataRadar.TryGetValue(simaiChart.Fumen, out cache))
            {
                result = cache.Snapshot;
            }
            else
            {
                result = await ChartRadarService.AnalyzeAsync(simaiChart, cts);
            }
            if (cts.IsCancellationRequested || this == null || result.IsCancelled)
            {
                return;
            }
            using PooledList<float> scores = new();
            if (result.DimensionOrder.Count != 7)
            {
                MajDebug.LogError($"[MajRadar] Unexpected dimension count: {result.DimensionOrder.Count}");
                return;
            }
            if (result.IsSuccess)
            {
                if (cache.IsValid)
                {
                    scores.AddRange(cache.Scores.Span);
                }
                else
                {
                    foreach (var dimension in result.DimensionOrder)
                    {
                        scores.Add((float)((result.Scores[dimension] / 250f) ?? 0f));
                    }
                }
                SetRadar(scores, (float)(result.FittedConstant ?? 0f));
                if (!cache.IsValid)
                {
                    Cache.MaidataRadar.Set(simaiChart.Fumen, new()
                    {
                        IsValid = true,
                        Snapshot = result,
                        Scores = scores.ToArray(),
                        Timestamp = DateTime.Now
                    });
                }
            }
            else
            {
                MajDebug.LogError($"[MajRadar] Error while processing radar values{result.Errors}");
            }
        }

#if !GODOT
        public void SetRadar(IList<float> scores, float esti)
        {
            if (_radarMaterial == null)
            {
                MajDebug.LogError("[MajRadar] Radar material is not initialized.");
                return;
            }

            var scoreZero = new PooledList<float> { 0, 0, 0, 0, 0, 0, 0 };

            // Only the six displayed axes have matching fill and outline colors.
            var maxIndex = 0;
            for (var i = 0; i < _scoreHandles.Length; i++)
            {
                if (scores[i] > scores[maxIndex])
                {
                    maxIndex = i;
                }
                var index = i;
                _scoreHandles[index].TryCancel();
                _scoreHandles[index] = LMotion.Create(scoreZero[index], scores[index], 0.5f)
                .WithEase(Ease.OutCubic)
                .Bind(value =>
                {
                    scoreZero[index] = value;
                    _radarMaterial.SetFloat($"_V{index}", value);
                });
            }

            // 颜色切换动画
            Color startFill = _radarMaterial.GetColor("_FillColor");
            Color targetFill = _radarFillColors[maxIndex];

            _fillColorHandle.TryCancel();
            _fillColorHandle = LMotion.Create(startFill, targetFill, 0.5f)
            .Bind(color =>
            {
                _radarMaterial.SetColor("_FillColor", color);
            });

            Color startOutline = _radarMaterial.GetColor("_OutlineColor");
            Color targetOutline = _radarOutlineColors[maxIndex];

            _outlineColorHandle.TryCancel();
            _outlineColorHandle = LMotion.Create(startOutline, targetOutline, 0.5f)
            .Bind(color =>
            {
                _radarMaterial.SetColor("_OutlineColor", color);
            });

            // 估算值数字滚动动画
            if (esti > 0)
            {
                float currentEsti = float.TryParse(_estiText.text, out var oldValue)
                ? oldValue
                : 0f;

                _estiHandle.TryCancel();
                _estiHandle = LMotion.Create(currentEsti, esti, 0.5f)
                .WithEase(Ease.OutCubic)
                .Bind(value =>
                {
                    _estiText.text = value.ToString("F2");
                });
            }
            else
            {
                _estiText.text = "";
            }
        }

        private void OnDestroy()
        {
            // The motions bind to this component's material and text, which are destroyed with it.
            for (var i = 0; i < _scoreHandles.Length; i++)
            {
                _scoreHandles[i].TryCancel();
            }
            _fillColorHandle.TryCancel();
            _outlineColorHandle.TryCancel();
            _estiHandle.TryCancel();
        }
#else
        /// <summary>Connects the source score and color transitions to Godot's tween step.</summary>
        /// <param name="scores">Normalized values in the chart dimension order.</param>
        /// <param name="estimate">The estimated chart constant.</param>
        private void SetRadar(IList<float> scores, float estimate)
        {
            _motion.TryCancel();
            _panel.Show();
            _motion = _panel.CreateTween().SetParallel();
            var maximum = 0;
            for (var i = 0; i < _fills.Length; i++)
            {
                if (scores[i] > scores[maximum])
                {
                    maximum = i;
                }
                var axis = "_V" + i;
                _motion.TweenMethod(Callable.From<float>(value => _material.SetShaderParameter(axis, value)),
                    0f, scores[i], 0.5).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            }
            FadeColor("_FillColor", _fills[maximum]);
            FadeColor("_OutlineColor", _outlines[maximum]);
            if (estimate > 0)
            {
                float.TryParse(_estimate.Text, out var start);
                _motion.TweenMethod(Callable.From<float>(value => _estimate.Text = value.ToString("F2")),
                    start, estimate, 0.5).SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
            }
            else
            {
                _estimate.Text = string.Empty;
            }
        }

        /// <summary>Applies the half-second linear transition from the currently displayed shader color.</summary>
        /// <param name="parameter">The fill or outline property.</param>
        /// <param name="target">The exported target axis color.</param>
        private void FadeColor(string parameter, Color target)
        {
            var value = _material.GetShaderParameter(parameter);
            var start = value.VariantType == Variant.Type.Color ? value.AsColor() : target;
            _motion!.TweenMethod(Callable.From<Color>(color => _material.SetShaderParameter(parameter, color)),
                start, target, 0.5);
        }
#endif

        /// <summary>Advances the selection debounce and delivers a current analysis to the panel.</summary>
        internal void LateUpdate()
        {
            if (_currentSongDetail is null)
            {
                return;
            }
            else if (_loadTimer < LoadDebounceIntervalSec)
            {
                _loadTimer += MajTimeline.DeltaTime;
                _loadDelayTimer -= MajTimeline.DeltaTime;
                return;
            }
            else if (_loadDelayTimer > 0)
            {
                _loadDelayTimer -= MajTimeline.DeltaTime;
                return;
            }
            else if (_maidataLoadTask is null)
            {
                if (_cancellationToken.IsCancellationRequested)
                {
                    _currentSongDetail = null;
                    _loadTimer = 0f;
                    return;
                }
                _maidataLoadTask = _currentSongDetail.GetMaidataAsync(true, token: _cancellationToken).AsTask();
#if GODOT
                PlayerSession.Instance.TrackSelectionTask(_maidataLoadTask, _cancellationToken,
                    $"[{nameof(MajRadarDisplayer)}]Load maidata");
#else
                _maidataLoadTask.Register($"[{nameof(MajRadarDisplayer)}]Load maidata");
                ListManager.AllBackgroundTasks.Add(_maidataLoadTask);
#endif
                return;
            }
            else if (!_maidataLoadTask.IsCompleted)
            {
                return;
            }
            try
            {
                if (_maidataLoadTask.IsCompletedSuccessfully)
                {
                    var simaiFile = _maidataLoadTask.Result;
                    var simaiChart = simaiFile.Charts[(int)_currentLevel];
#if GODOT
                    if (!simaiChart.IsEmpty)
                    {
                        var analysis = AnalyzeSelectionAsync(simaiChart, _cancellationToken);
                        PlayerSession.Instance.TrackSelectionTask(analysis, _cancellationToken,
                            $"[{nameof(MajRadarDisplayer)}]Chart analyze");
                    }
#else
                    ListManager.AllBackgroundTasks.Add(AnalyzeSelectionAsync(simaiChart, _cancellationToken)
                        .Register($"[{nameof(MajRadarDisplayer)}]Chart analyze"));
#endif
                }
                else if (_maidataLoadTask.Exception is { } error)
                {
                    MajDebug.LogException(error);
                }
            }
            finally
            {
                _currentSongDetail = null;
                _maidataLoadTask = null;
                _loadTimer = 0f;
            }
        }

        public void SetRadarFromSongDetail(ISongDetail songDetail, ChartLevel level, int loadDelayMS = 0, CancellationToken token = default)
        {
#if GODOT
            _maidataLoadTask = null;
#endif
            _currentSongDetail = songDetail;
            _currentLevel = level;
            SetRadar(new PooledList<float> { 0, 0, 0, 0, 0, 0, 0 }, 0);
            _cancellationToken = token;
            _loadDelayTimer = loadDelayMS / 1000f;
        }
    }
}
