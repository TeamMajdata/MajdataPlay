#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
#else
using ExCSS;
using MajdataPlay.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
#endif
using MajdataPlay.Diagnostics;
using MajdataPlay.Utils;
using MajSimai;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#nullable enable
namespace MajdataPlay.Scenes.List
{
#if GODOT
    /// <summary>Displays the original metadata fields and deferred timing information on the converted labels.</summary>
    internal sealed class ChartMetadataDisplayer
    {
        /// <summary>The original online identifier, empty for local files.</summary>
        private readonly SceneText _onlineIdDisplayer;

        /// <summary>The displayed chart designer for the selected difficulty.</summary>
        private readonly SceneText _charter;

        /// <summary>The song title bound to the source marquee.</summary>
        private readonly SceneText _title;

        /// <summary>The song artist bound to the source marquee.</summary>
        private readonly SceneText _artist;

        /// <summary>The tempo or tempo range reported by ChartAnalyzer.</summary>
        private readonly SceneText _bpmDisplayer;

        /// <summary>The source chart duration label.</summary>
        private readonly SceneText _durationDisplayer;

        /// <summary>Binds the six original text fields.</summary>
        /// <param name="panel">Converted ChartMetadataDisplayer root.</param>
        internal ChartMetadataDisplayer(Control panel)
        {
            _onlineIdDisplayer = new SceneText(panel.GetNode<Label>("ID"));
            _charter = new SceneText(panel.GetNode<Label>("Designer"));
            _title = new SceneText(panel.GetNode<Label>("Title"));
            _artist = new SceneText(panel.GetNode<Label>("Artist"));
            _bpmDisplayer = new SceneText(panel.GetNode<Label>("InfoB/BPM/Text"));
            _durationDisplayer = new SceneText(panel.GetNode<Label>("InfoB/Length/Text"));
        }
#else
    public class ChartMetadataDisplayer : MonoBehaviour
    {
        [SerializeField]
        [FormerlySerializedAs("onlineIdText")]
        TextMeshProUGUI _onlineIdDisplayer;

        [SerializeField]
        [FormerlySerializedAs("charter")]
        TextMeshProUGUI _charter;

        [SerializeField]
        [FormerlySerializedAs("title")]
        TextMeshProUGUI _title;

        [SerializeField]
        [FormerlySerializedAs("artist")]
        TextMeshProUGUI _artist;

        [SerializeField]
        [FormerlySerializedAs("bpmDisplayer")]
        TextMeshProUGUI _bpmDisplayer;

        [SerializeField]
        [FormerlySerializedAs("durationDisplayer")]
        TextMeshProUGUI _durationDisplayer;

#endif
        float _loadTimer = 0f;
        float _loadDelayTimer = 0f;

        ISongDetail? _currentSongDetail;
        ChartLevel _currentLevel;
        Task<SimaiFile>? _maidataLoadTask;
        CancellationToken _cancellationToken = default;

        const float LOAD_DEBOUNCE_INTERVAL_SEC = 0.4f;

#if GODOT
        /// <summary>Advances the source selection debounce and publishes a completed chart analysis.</summary>
        internal void LateUpdate()
#else
        void LateUpdate()
#endif
        {
            if(_currentSongDetail is null)
            {
                return;
            }
            else if (_loadTimer < LOAD_DEBOUNCE_INTERVAL_SEC)
            {
                _loadTimer += MajTimeline.DeltaTime;
                _loadDelayTimer -= MajTimeline.DeltaTime;
                return;
            }
            else if(_loadDelayTimer > 0)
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
                    $"[{nameof(ChartMetadataDisplayer)}]Load maidata");
#else
                _maidataLoadTask.Register($"[{nameof(ChartMetadataDisplayer)}]Load maidata");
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
                    var analyzeResult = ChartAnalyzer.AnalyzeMaidata(simaiChart);
                    if (analyzeResult.Length == TimeSpan.Zero)
                    {
                        return;
                    }
                    if (analyzeResult.MaxBPM != analyzeResult.MinBPM)
                    {
                        _bpmDisplayer.text = $"{analyzeResult.MinBPM}-{analyzeResult.MaxBPM}";
                    }
                    else
                    {
                        _bpmDisplayer.text = $"{analyzeResult.MaxBPM}";
                    }
                    _durationDisplayer.text = $"{(int)analyzeResult.Length.TotalMinutes}:{analyzeResult.Length.Seconds:00}";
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

        public void SetMetadataFromSongDetail(ISongDetail songDetail, ChartLevel level, int loadDelayMS = 0, CancellationToken token = default)
        {
            if (songDetail is OnlineSongDetail onlineSongDetail)
            {
                _onlineIdDisplayer.text = $"ID: {onlineSongDetail.Id}";
            }
            else
            {
                _onlineIdDisplayer.text = string.Empty;
            }
#if GODOT
            // A completed task from the previous selection may still await its next host frame.
            _maidataLoadTask = null;
#endif
            _currentSongDetail = songDetail;
            _currentLevel = level;
            _title.text = songDetail.Title;
            _artist.text = songDetail.Artist;
            _charter.text = songDetail.Designers[(int)level];

            _bpmDisplayer.text = "--";
            _durationDisplayer.text = "--:--";

            _cancellationToken = token;
            _loadDelayTimer = loadDelayMS / 1000f;
        }
    }
}
