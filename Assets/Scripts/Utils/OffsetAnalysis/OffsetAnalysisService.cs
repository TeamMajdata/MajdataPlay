using Cysharp.Threading.Tasks;
using MajOffset;
using MajdataPlay.Diagnostics;
using MajdataPlay.IO;
using MajdataPlay.Settings;
using MajdataPlay.Utils;
using System;
using System.Threading;

namespace MajdataPlay.Utils.OffsetAnalysis
{
    /// <summary>Measures a chart's offset against its audio and stores the result in the chart settings.</summary>
    public static class OffsetAnalysisService
    {
        /// <summary>
        /// Measures the offset of one difficulty and, when the result is trustworthy, writes it into
        /// <paramref name="chartSetting"/> in the current offset unit. A chart that was already
        /// measured is skipped, so this can be called on every load.
        /// </summary>
        /// <param name="detail">The chart the difficulty belongs to.</param>
        /// <param name="levelIndex">The difficulty index in the metadata.</param>
        /// <param name="chartSetting">The per-chart settings to read and update.</param>
        /// <param name="sample">The loaded audio track; only BASS backends expose their PCM.</param>
        /// <param name="token">Cancels the decode.</param>
        /// <returns>The measurement, or null when nothing was measured.</returns>
        /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
        public static async UniTask<OffsetAnalysisResult?> AnalyzeAndStoreAsync(
            ISongDetail detail,
            int levelIndex,
            ChartSetting chartSetting,
#if GODOT
            IPcmSource? sample,
#else
            AudioSampleWrap? sample,
#endif
            CancellationToken token = default)
        {
            if (chartSetting.OffsetAutoAnalyzed)
            {
                return null;
            }

            if (sample is not IPcmSource pcmSource)
            {
                MajDebug.LogInfo(nameof(OffsetAnalysisService), "[Offset] the audio backend does not expose PCM");
                return null;
            }

            var file = await detail.GetMaidataAsync(token: token);
            if (levelIndex < 0 || levelIndex >= file.Charts.Length)
            {
                return null;
            }

            var chart = file.Charts[levelIndex];
            if (chart.NoteTimings.Length == 0)
            {
                return null;
            }

            // chart-relative seconds; &first is applied by the analyzer
            var notes = new double[chart.NoteTimings.Length];
            for (var i = 0; i < notes.Length; i++)
            {
                notes[i] = chart.NoteTimings[i].Timing;
            }

            float[] pcm;
            try
            {
                pcm = await pcmSource.DecodeMonoAsync(OffsetAnalyzer.SampleRate, token);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                // A backend that cannot hand out its samples must not abort the chart load.
                MajDebug.LogWarning(nameof(OffsetAnalysisService), $"[Offset] cannot decode the track: {e.Message}");
                return null;
            }

            await UniTask.SwitchToThreadPool();

            OffsetAnalysisResult result;
            try
            {
                using var analyzer = new OffsetAnalyzer();
                result = analyzer.Measure(pcm, notes, file.Offset);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                MajDebug.LogWarning(nameof(OffsetAnalysisService), $"[Offset] analysis failed: {e.Message}");
                return null;
            }

            MajDebug.LogInfo(nameof(OffsetAnalysisService),
                $"[Offset] Δ={result.DeltaMilliseconds:+0.0;-0.0} ms  {result.Confidence}  " +
                $"contrast={result.CombContrast:F2} spread={result.NoteScatterMilliseconds:F1} " +
                $"drift={result.DriftMilliseconds:F1} notes={result.NoteCount}");

            if (result.Confidence is OffsetConfidence.Unreliable)
            {
                // Leave the chart untouched and let the next load try again with a fresh analysis.
                return result;
            }

            var seconds = (float)(result.DeltaMilliseconds / 1000.0);
            chartSetting.Unit = MajEnv.UserSettings.Judge.OffsetUnit;
            chartSetting.AudioOffset = chartSetting.Unit == OffsetUnitOption.Second
                ? seconds
                : seconds / MajEnv.FRAME_LENGTH_SEC;
            chartSetting.OffsetAutoAnalyzed = true;
            ChartSettingStorage.Save();

            return result;
        }
    }
}
