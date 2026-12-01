#nullable enable
using System;
using MajdataPlay.Collections;
using MajdataPlay.Diagnostics;
using MajdataPlay.Scenes.Game;
using Newtonsoft.Json;
using UnityEngine;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Feeds the phone dashboard: samples gameplay statistics every <see cref="SampleInterval"/> seconds, keeps the exact
    /// final result through the result scenes, and encodes the song cover and density graph into PNGs for Java. The final
    /// result and its artwork are captured from <see cref="GamePlayManager.ResultRecorded"/>, before the game scene
    /// releases its textures. Statistics and artwork are delivered on independent backoffs. Main thread only.
    /// </summary>
    internal sealed class DashboardStatsBridge : IDisposable
    {
        /// <summary>The interval between statistics samples, in seconds.</summary>
        public const float SampleInterval = .1f;
        /// <summary>The encoded cover size in pixels.</summary>
        private const int CoverSize = 192;
        /// <summary>The encoded density graph width in pixels.</summary>
        private const int GraphWidth = 640;
        /// <summary>The encoded density graph height in pixels.</summary>
        private const int GraphHeight = 100;

        /// <summary>The Java session.</summary>
        private readonly IAndroidDashboardBridge _bridge;
        /// <summary>Returns the current unscaled time in seconds.</summary>
        private readonly Func<float> _clock;
        /// <summary>Retains the live and final statistics across result scenes.</summary>
        private readonly DashboardStatsRetention<StatsFrame> _stats = new();
        /// <summary>Encoded artwork waiting for delivery.</summary>
        private readonly DashboardArtworkQueue _artwork = new();
        /// <summary>The backoff of the statistics delivery.</summary>
        private readonly AndroidControllerRetry _statsRetry = new(1f, 30f);
        /// <summary>The backoff of the artwork delivery.</summary>
        private readonly AndroidControllerRetry _artworkRetry = new(1f, 30f);
        /// <summary>Sends one artwork slot; cached so that a retry allocates nothing.</summary>
        private readonly Func<IAndroidDashboardBridge, int, byte[], bool> _sendArtwork;
        /// <summary>The time of the next statistics sample.</summary>
        private float _nextSample;
        /// <summary>The game instance whose artwork was last queued.</summary>
        private int _artworkGame;
        /// <summary>The cover sprite last queued.</summary>
        private int _coverId;
        /// <summary>The density graph texture last queued.</summary>
        private int _graphId;

        /// <summary>Creates the bridge and captures final results until <see cref="Dispose"/>.</summary>
        /// <param name="bridge">The Java session.</param>
        /// <param name="clock">Returns the current unscaled time in seconds.</param>
        public DashboardStatsBridge(IAndroidDashboardBridge bridge, Func<float> clock)
        {
            _bridge = bridge;
            _clock = clock;
            _sendArtwork = SendArtwork;
            GamePlayManager.ResultRecorded += OnResultRecorded;
            IsCapturing = true;
        }

        /// <summary>
        /// Returns the scene name Java expects. The game's enum spells the practice scene <c>Parctice</c>; the dashboard
        /// receives <c>Practice</c>, and every other scene keeps its enum name.
        /// </summary>
        /// <param name="scene">The current scene.</param>
        /// <returns>The scene name for the statistics document.</returns>
        public static string SceneName(MajScenes scene)
        {
            return scene == MajScenes.Parctice ? "Practice" : scene.ToString();
        }

        /// <summary>
        /// Resolves the scene from the active Unity scene name. The practice scene asset is named <c>Practice</c> while
        /// the enum spells it <c>Parctice</c>, so the stock exact-name lookup of the scene switcher cannot track it.
        /// </summary>
        /// <param name="activeSceneName">The name of the active Unity scene.</param>
        /// <param name="fallback">The scene returned when the name matches no scene.</param>
        /// <returns>The resolved scene, or <paramref name="fallback"/>.</returns>
        public static MajScenes ResolveScene(string activeSceneName, MajScenes fallback)
        {
            if (activeSceneName == "Practice")
            {
                return MajScenes.Parctice;
            }
            return Enum.TryParse<MajScenes>(activeSceneName, false, out var scene) && Enum.IsDefined(typeof(MajScenes), scene)
                ? scene : fallback;
        }

        /// <summary>Gets whether the bridge captures final results; false after <see cref="Dispose"/>.</summary>
        public bool IsCapturing { get; private set; }

        /// <summary>Samples and delivers the statistics at a limited rate, and retries pending artwork.</summary>
        /// <param name="scene">The current scene.</param>
        /// <param name="game">The game manager, or null outside a game.</param>
        /// <param name="counter">The object counter of the game, or null.</param>
        /// <param name="externalActive">Whether an external display owns the output, so live artwork is worth encoding.</param>
        public void Update(MajScenes scene, GamePlayManager? game, ObjectCounter? counter, bool externalActive)
        {
            var now = _clock();
            var inGame = scene == MajScenes.Game;
            var inResult = scene == MajScenes.Result || scene == MajScenes.TotalResult;
            // The retention follows every frame: a new game or leaving the results drops the retained artwork too.
            if (_stats.Advance(inGame, inResult, game != null ? game.GetInstanceID() : 0))
            {
                ResetArtwork();
                _nextSample = 0;
            }
            if (now >= _nextSample)
            {
                _nextSample = now + SampleInterval;
                Sample(now, scene, game, counter, inGame, inResult, externalActive);
            }
            DeliverArtwork(now);
        }

        /// <summary>Stops capturing final results.</summary>
        public void Dispose()
        {
            GamePlayManager.ResultRecorded -= OnResultRecorded;
            IsCapturing = false;
        }

        /// <summary>
        /// Captures the exact final result and its artwork before the game scene releases its textures. The record is
        /// committed first, so an artwork failure cannot discard it.
        /// </summary>
        /// <param name="game">The finishing game manager.</param>
        /// <param name="counter">The object counter of the finishing game.</param>
        /// <param name="result">The recorded result.</param>
        private void OnResultRecorded(GamePlayManager game, ObjectCounter counter, GameResult result)
        {
            try
            {
                if (_stats.Advance(true, false, game.GetInstanceID()))
                {
                    ResetArtwork();
                }
                var frame = ReadStats(game, counter);
                var judge = JudgeDetail.UnpackJudgeRecord(result.JudgeRecord.TotalJudgeInfo);
                frame.Achievement = result.Acc.DX;
                frame.Dx = result.DXScore;
                frame.Critical = judge.CriticalPerfect;
                frame.Perfect = judge.Perfect;
                frame.Great = judge.Great;
                frame.Good = judge.Good;
                frame.Miss = judge.Miss;
                frame.Fast = result.Fast;
                frame.Late = result.Late;
                _stats.Capture(frame, true);
                _nextSample = 0;
            }
            catch (Exception e)
            {
                MajDebug.LogWarning(nameof(DashboardStatsBridge), "Final stats not captured: " + e.Message);
                return;
            }
            try
            {
                QueueArtwork(game);
            }
            catch (Exception e)
            {
                MajDebug.LogWarning(nameof(DashboardStatsBridge), "Final artwork not captured: " + e.Message);
            }
            DeliverArtwork(_clock());
        }

        /// <summary>Captures live statistics of a running game and sends the dashboard heartbeat.</summary>
        /// <param name="now">The current time in seconds.</param>
        /// <param name="scene">The current scene.</param>
        /// <param name="game">The game manager, or null.</param>
        /// <param name="counter">The object counter, or null.</param>
        /// <param name="inGame">Whether the game scene is active.</param>
        /// <param name="inResult">Whether a result scene is active.</param>
        /// <param name="externalActive">Whether an external display owns the output.</param>
        private void Sample(float now, MajScenes scene, GamePlayManager? game, ObjectCounter? counter,
                            bool inGame, bool inResult, bool externalActive)
        {
            try
            {
                if (inGame && !_stats.IsFinal && game != null && counter != null)
                {
                    _stats.Capture(ReadStats(game, counter), false);
                    if (externalActive)
                    {
                        QueueArtwork(game);
                    }
                }
            }
            catch (Exception e)
            {
                MajDebug.LogWarning(nameof(DashboardStatsBridge), "Live stats not sampled: " + e.Message);
            }
            if (!_statsRetry.IsReady(now))
            {
                return;
            }
            try
            {
                var frame = _stats.Frame ?? new StatsFrame();
                frame.Scene = SceneName(scene);
                frame.Result = inResult && _stats.IsFinal;
                _bridge.SetStats(JsonConvert.SerializeObject(frame));
                if (_statsRetry.Succeed())
                {
                    MajDebug.LogInfo(nameof(DashboardStatsBridge), "Stats delivery recovered");
                }
            }
            catch (Exception e)
            {
                var delay = _statsRetry.Fail(now);
                MajDebug.LogWarning(nameof(DashboardStatsBridge), $"Stats delivery failed, retry in {delay:0.#}s: {e.Message}");
            }
        }

        /// <summary>Delivers pending artwork on its own backoff.</summary>
        /// <param name="now">The current time in seconds.</param>
        private void DeliverArtwork(float now)
        {
            if (!_artwork.HasWork || !_artworkRetry.IsReady(now))
            {
                return;
            }
            try
            {
                if (_artwork.Deliver(_bridge, _sendArtwork))
                {
                    _artworkRetry.Succeed();
                }
                else
                {
                    // Java had no live session to take the artwork; keep it and try again later.
                    _artworkRetry.Fail(now);
                }
            }
            catch (Exception e)
            {
                var delay = _artworkRetry.Fail(now);
                MajDebug.LogWarning(nameof(DashboardStatsBridge), $"Artwork delivery failed, retry in {delay:0.#}s: {e.Message}");
            }
        }

        /// <summary>Sends one artwork slot.</summary>
        /// <param name="bridge">The Java session.</param>
        /// <param name="kind">The artwork slot.</param>
        /// <param name="png">The encoded PNG, or an empty array to clear the slot.</param>
        /// <returns>True when a live session took the artwork.</returns>
        private static bool SendArtwork(IAndroidDashboardBridge bridge, int kind, byte[] png)
        {
            return bridge.SetArtwork(kind, png);
        }

        /// <summary>Reads the live dashboard statistics of a running game.</summary>
        /// <param name="game">The running game manager.</param>
        /// <param name="counter">The object counter of the running game.</param>
        /// <returns>A new statistics frame.</returns>
        private static StatsFrame ReadStats(GamePlayManager game, ObjectCounter counter)
        {
            var snapshot = game.DashboardSnapshot;
            ref readonly var judge = ref counter.JudgeStats;
            Color32 color = snapshot.LevelColor;
            return new StatsFrame
            {
                Game = true,
                Title = snapshot.Title,
                Artist = snapshot.Artist,
                Designer = snapshot.Designer,
                Level = snapshot.Level,
                LevelColor = unchecked((int)0xff000000) | color.r << 16 | color.g << 8 | color.b,
                Seconds = Mathf.Clamp(snapshot.Seconds, 0, Mathf.Max(0, snapshot.Length)),
                Length = snapshot.Length,
                Combo = counter.CurrentCombo,
                Dx = counter.RemainingDxScore,
                Achievement = counter.AccurateStats.Achievement_C,
                Critical = judge.TotalCriticalCount,
                Perfect = judge.TotalPerfectCount,
                Great = judge.TotalGreatCount,
                Good = judge.TotalGoodCount,
                Miss = judge.TotalMissCount,
                Fast = judge.TotalFastCount,
                Late = judge.TotalLateCount
            };
        }

        /// <summary>Drops retained artwork and clears the dashboard, for a new game or after leaving the results.</summary>
        private void ResetArtwork()
        {
            _artwork.Reset();
            _artworkGame = 0;
            _coverId = 0;
            _graphId = 0;
        }

        /// <summary>Encodes the cover and density graph of a game when they changed, and keeps the PNGs until delivered.</summary>
        /// <param name="game">The game manager that owns the artwork.</param>
        private void QueueArtwork(GamePlayManager game)
        {
            if (_artworkGame != game.GetInstanceID())
            {
                _artworkGame = game.GetInstanceID();
                _coverId = 0;
                _graphId = 0;
            }
            var snapshot = game.DashboardSnapshot;
            var cover = snapshot.Cover;
            if (cover != null && _coverId != cover.GetInstanceID())
            {
                _artwork.Queue(DashboardArtworkQueue.Cover, EncodeArtwork(cover.texture, cover.rect, CoverSize, CoverSize));
                _coverId = cover.GetInstanceID();
            }
            var graph = snapshot.Graph;
            if (graph != null && graph.width > 1 && _graphId != graph.GetInstanceID())
            {
                _artwork.Queue(DashboardArtworkQueue.Graph,
                    EncodeArtwork(graph, new Rect(0, 0, graph.width, graph.height), GraphWidth, GraphHeight));
                _graphId = graph.GetInstanceID();
            }
        }

        /// <summary>Encodes a small static image; live gameplay frames are never read back for the phone dashboard.</summary>
        /// <param name="source">The source texture.</param>
        /// <param name="crop">The source region in pixels.</param>
        /// <param name="width">The encoded width.</param>
        /// <param name="height">The encoded height.</param>
        /// <returns>The encoded PNG.</returns>
        private static byte[] EncodeArtwork(Texture source, Rect crop, int width, int height)
        {
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            Texture2D? image = null;
            try
            {
                Graphics.Blit(source, target, new Vector2(crop.width / source.width, crop.height / source.height),
                    new Vector2(crop.x / source.width, crop.y / source.height));
                RenderTexture.active = target;
                image = new Texture2D(width, height, TextureFormat.RGBA32, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                return image.EncodeToPNG();
            }
            finally
            {
                RenderTexture.active = previous;
                if (image != null)
                {
                    UnityEngine.Object.Destroy(image);
                }
                RenderTexture.ReleaseTemporary(target);
            }
        }

        /// <summary>The statistics document of the phone dashboard. The JSON names are part of the Java contract.</summary>
        internal sealed class StatsFrame
        {
            /// <summary>Gets or sets whether a game is running or was recorded.</summary>
            [JsonProperty("game")]
            public bool Game { get; set; }
            /// <summary>Gets or sets whether the frame is the final result shown on a result scene.</summary>
            [JsonProperty("result")]
            public bool Result { get; set; }
            /// <summary>Gets or sets the scene name, see <see cref="SceneName"/>.</summary>
            [JsonProperty("scene")]
            public string Scene { get; set; } = string.Empty;
            /// <summary>Gets or sets the song title.</summary>
            [JsonProperty("title")]
            public string Title { get; set; } = string.Empty;
            /// <summary>Gets or sets the artist.</summary>
            [JsonProperty("artist")]
            public string Artist { get; set; } = string.Empty;
            /// <summary>Gets or sets the chart designer.</summary>
            [JsonProperty("designer")]
            public string Designer { get; set; } = string.Empty;
            /// <summary>Gets or sets the chart level.</summary>
            [JsonProperty("level")]
            public string Level { get; set; } = string.Empty;
            /// <summary>Gets or sets the packed ARGB level color.</summary>
            [JsonProperty("levelColor")]
            public int LevelColor { get; set; }
            /// <summary>Gets or sets the playback position in seconds.</summary>
            [JsonProperty("seconds")]
            public float Seconds { get; set; }
            /// <summary>Gets or sets the audio length in seconds.</summary>
            [JsonProperty("length")]
            public float Length { get; set; }
            /// <summary>Gets or sets the achievement in percent.</summary>
            [JsonProperty("achievement")]
            public double Achievement { get; set; }
            /// <summary>Gets or sets the combo.</summary>
            [JsonProperty("combo")]
            public long Combo { get; set; }
            /// <summary>Gets or sets the remaining or final DX score.</summary>
            [JsonProperty("dx")]
            public long Dx { get; set; }
            /// <summary>Gets or sets the critical perfect count.</summary>
            [JsonProperty("critical")]
            public long Critical { get; set; }
            /// <summary>Gets or sets the perfect count.</summary>
            [JsonProperty("perfect")]
            public long Perfect { get; set; }
            /// <summary>Gets or sets the great count.</summary>
            [JsonProperty("great")]
            public long Great { get; set; }
            /// <summary>Gets or sets the good count.</summary>
            [JsonProperty("good")]
            public long Good { get; set; }
            /// <summary>Gets or sets the miss count.</summary>
            [JsonProperty("miss")]
            public long Miss { get; set; }
            /// <summary>Gets or sets the fast count.</summary>
            [JsonProperty("fast")]
            public long Fast { get; set; }
            /// <summary>Gets or sets the late count.</summary>
            [JsonProperty("late")]
            public long Late { get; set; }
        }
    }
}
