using Sdk = MajdataNet.Client.Models;
using System;
using System.Collections;
using System.Threading.Tasks;
using LitMotion;
using MajdataPlay.Behaviours.UI;
using MajdataPlay.Collections;
using MajdataPlay.Databases;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Net.Models;
using MajdataPlay.Recording;
using MajdataPlay.Tests.Game.GamePlay.PlayMode.Support;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.List;
using MajdataPlay.Scenes.Result;
using MajdataPlay.Scenes.Result.Components;
using MajdataPlay.Scenes.Result.Components.Indicators;
using MajdataPlay.Settings;
using MajdataPlay.Tests.Game.Scenes.PlayMode.Support;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using TMPro;
using Unity.VectorGraphics;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

#nullable enable
namespace MajdataPlay.Tests.Game.Scenes.PlayMode.ResultScene
{
    /// <summary>Runs the full result screen for a finished game with stub services and fake audio.</summary>
    public class ResultScreenFlowTests : SceneTestBase
    {
        /// <summary>The SFX the result screen plays.</summary>
        private static readonly string[] s_sfx =
        {
            "bgm_result.mp3", "clear.wav", "SSS+.wav", "SSS.wav", "SS+.wav", "SS.wav", "S+.wav", "S.wav",
            "ap_comment.wav", "ap_comment_2.wav", "fc_comment.wav", "fc_comment_2.wav",
            "clear_comment.wav", "clear_comment_2.wav", "clear_comment_3.wav", "clear_comment_4.wav",
            "fail_comment.wav", "fail_comment_2.wav", "fail_comment_3.wav", "fail_comment_4.wav", "fail_comment_5.wav",
            "dian_zan.wav",
        };

        /// <summary>The canvas holding the scene objects.</summary>
        private Transform _canvas = null!;

        /// <summary>The played song.</summary>
        private FakeSongDetail _song = null!;

        /// <summary>Creates the services the result screen uses.</summary>
        [SetUp]
        public void SetUp()
        {
            _canvas = CreateCanvas();
            CreateRuntimeDatabase();
            CreateGameManagerStub();
            CreateSceneSwitcherStub();
            CreateAudioManager(s_sfx);
            _song = new FakeSongDetail("majtest-result-flow", "Result Song", "1", "2", "3", "4", "13+") { Cover = CreateSprite("Cover") };
            MajEnv.RuntimeConfig!.List.SelectedDiff = ChartLevel.Master;
            AddCleanup(() =>
            {
                while (SongStorage.IsInMyFavorites(_song))
                {
                    SongStorage.RemoveFromMyFavorites(_song);
                }
            });
        }

        /// <summary>Installs a finished game.</summary>
        /// <param name="mode">The game mode.</param>
        /// <param name="dx">The DX achievement.</param>
        /// <param name="detail">The judge detail.</param>
        /// <param name="diffs">The note judge differences in milliseconds.</param>
        /// <param name="song">The played song, or null for <see cref="_song"/>.</param>
        /// <param name="playbackRecord">The recorded input of the play, or null without a complete recording.</param>
        private void InstallGame(GameMode mode, double dx, JudgeDetail detail, float[] diffs, ISongDetail? song = null,
            Sdk.PlaybackRecord? playbackRecord = null)
        {
            song ??= _song;
            var info = new GameInfo(mode, new[] { song }, new[] { ChartLevel.Master });
            info.RecordResult(new GameResult
            {
                SongDetail = song,
                Level = ChartLevel.Master,
                Acc = new Accurate { DX = dx, Classic = dx - 1 },
                JudgeRecord = detail,
                JudgeStyle = JudgeStyleOption.DEFAULT,
                Fast = 3,
                Late = 4,
                DXScore = 900,
                TotalDXScore = 1000,
                NoteJudgeDiffs = diffs,
                PlaybackRecord = playbackRecord,
            });
            Majdata<GameInfo>.Free();
            Majdata<GameInfo>.Instance = info;
        }

        /// <summary>Creates the result screen with every displayer it fills.</summary>
        /// <returns>The inactive manager.</returns>
        private ResultScreenManager CreateScreen()
        {
            var manager = AddInactiveUi<ResultScreenManager>("Result", _canvas);
            CreateResultConfirmButton(manager);
            foreach (var field in new[]
            {
                "title", "artist", "designer", "level", "accDX", "accHistory", "rank", "criticalCount", "perfectCount", "greatCount",
                "goodCount", "missCount", "criticalLabel", "perfectLabel", "greatLabel", "goodLabel", "missLabel", "fastCount",
                "lateCount", "avgJudgeTime", "omg", "clearText",
            })
            {
                typeof(ResultScreenManager).GetField(field)!.SetValue(manager, CreateText(field, manager.transform));
            }
            var sub = Objects.Add<ResultsSubDisplayManager>("Sub", manager.transform);
            foreach (var row in new[] { "Note", "Hold", "Slide", "Touch", "Break" })
            {
                foreach (var column in new[] { "Critical", "Perfect", "Great", "Good", "Miss" })
                {
                    typeof(ResultsSubDisplayManager).GetField($"{row}_{column}")!.SetValue(sub, CreateText($"{row}_{column}", sub.transform));
                }
            }
            manager.subMonitorManager = sub;
            manager.xxlb = CreateRect("Xxlb", manager.transform);
            manager.xxlb.AddComponent<Animator>();
            var user = AddInactiveUi<UserInfoDisplayer>("User", manager.transform);
            PrivateMember.SetField(user, "_usernameDisplayer", CreateText("Name", user.transform));
            PrivateMember.SetField(user, "_userAvatarDisplayer", CreateImage("Avatar", user.transform));
            PrivateMember.SetField(user, "_errorIcon", CreateRect("AvatarError", user.transform));
            Activate(user);
            manager.userInfoDisplayer = user;
            manager.coverImg = CreateImage("Cover", manager.transform);
            var graph = Objects.Add<RawImage>("Graph", manager.transform);
            graph.rectTransform.sizeDelta = new Vector2(144, 40);
            manager._noteJudgeDiffGraph = graph;
            var favorite = CreateImage("Favorite", manager.transform).gameObject.AddComponent<FavoriteAdder>();
            favorite.HeartAdd = CreateSprite("Add");
            favorite.HeartRemove = CreateSprite("Remove");
            manager.favoriteAdder = favorite;
            manager.critColor = Color.yellow;
            manager.perfectColor = Color.red;
            manager.greatColor = Color.magenta;
            manager.goodColor = Color.green;
            PrivateMember.SetField(manager, "_levelCircleDisplayer", CreateImage("Circle", manager.transform));
            PrivateMember.SetField(manager, "_levelBGDisplayer", CreateImage("LevelBG", manager.transform));
            var dx = AddInactiveUi<DXScoreDisplayer>("DX", manager.transform);
            PrivateMember.SetField(dx, "_dxScoreSlider", Objects.Add<Slider>("Slider", dx.transform));
            PrivateMember.SetField(dx, "_dxScoreDisplayer", CreateText("DXText", dx.transform));
            Activate(dx);
            PrivateMember.SetField(manager, "_dxScoreDisplayer", dx);
            var indicators = CreateRect("Indicators", manager.transform);
            var indicator = AddInactiveUi<ScoreUploadIndicator>("ScoreUpload", indicators.transform);
            PrivateMember.SetField(indicator, "_uploadingIconDisplayer", Objects.Add<SVGImage>("Up", indicator.transform));
            PrivateMember.SetField(indicator, "_successIconDisplayer", Objects.Add<SVGImage>("Ok", indicator.transform));
            PrivateMember.SetField(indicator, "_errorIconDisplayer", Objects.Add<SVGImage>("Err", indicator.transform));
            PrivateMember.SetField(indicator, "_textDisplayer", CreateText("IndicatorText", indicator.transform));
            var record = AddInactiveUi<RecordSaveIndicator>("RecordSave", indicators.transform);
            PrivateMember.SetField(record, "_savingIconDisplayer", Objects.Add<SVGImage>("Saving", record.transform));
            PrivateMember.SetField(record, "_successIconDisplayer", Objects.Add<SVGImage>("Success", record.transform));
            var statusText = CreateText("Text", record.transform);
#if UNITY_EDITOR
            statusText.font = UnityEditor.AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                "Assets/Fonts/TMP Font Assets/UI/[UI]AlimamaFang.asset");
#endif
            PrivateMember.SetField(record, "_textDisplayer", statusText);
            PrivateMember.SetField(manager, "_recordSaveIndicator", record);
            var carousel = indicators.AddComponent<ResultIndicatorCarousel>();
            PrivateMember.SetField(carousel, "_indicators", new[]
            {
                indicator.gameObject.AddComponent<CanvasGroup>(),
                record.gameObject.AddComponent<CanvasGroup>()
            });
            var sender = AddInactiveUi<OnlineInteractionSender>("Sender", manager.transform);
            PrivateMember.SetField(sender, "_scoreUploadIndicator", indicator);
            Activate(sender);
            PrivateMember.SetField(manager, "_onlineInteractionSender", sender);
            PrivateMember.SetField(manager, "_feedbackPanel", CreateFeedbackPanel(manager, indicators));
            return manager;
        }

        /// <summary>Creates the separate feedback view required by the result screen.</summary>
        /// <param name="manager">The result screen which owns the view.</param>
        /// <param name="scoreIndicators">The status line hidden while feedback is open.</param>
        /// <returns>The configured panel, activated together with its parent screen.</returns>
        private SongFeedbackPanel CreateFeedbackPanel(ResultScreenManager manager, GameObject scoreIndicators)
        {
            var feedback = AddInactiveUi<SongFeedbackPanel>("Feedback", manager.transform);
            var panel = CreateRect("Panel", feedback.transform);
            var songResult = CreateRect("SongResult", feedback.transform);
            var entry = CreateRect("Entry", feedback.transform);
            PrivateMember.SetField(feedback, "_panel", panel);
            PrivateMember.SetField(feedback, "_songResult", songResult);
            PrivateMember.SetField(feedback, "_scoreIndicators", scoreIndicators);
            PrivateMember.SetField(feedback, "_feedbackEntry", entry);
            PrivateMember.SetField(feedback, "_feedbackEntryLabel", CreateText("EntryLabel", entry.transform));
            PrivateMember.SetField(feedback, "_scoreCanvasGroup", songResult.AddComponent<CanvasGroup>());
            PrivateMember.SetField(feedback, "_scoreIndicatorsCanvasGroup", scoreIndicators.AddComponent<CanvasGroup>());
            PrivateMember.SetField(feedback, "_feedbackCanvasGroup", panel.AddComponent<CanvasGroup>());
            PrivateMember.SetField(feedback, "_likeButton", Objects.Add<Button>("Like", panel.transform));
            PrivateMember.SetField(feedback, "_dislikeButton", Objects.Add<Button>("Dislike", panel.transform));
            PrivateMember.SetField(feedback, "_likeOutline", CreateRect("LikeOutline", panel.transform));
            PrivateMember.SetField(feedback, "_dislikeOutline", CreateRect("DislikeOutline", panel.transform));
            PrivateMember.SetField(feedback, "_commentInput", CreateInputField("Comment", panel.transform));
            PrivateMember.SetField(feedback, "_clearButton", Objects.Add<Button>("Clear", panel.transform));
            PrivateMember.SetField(feedback, "_status", CreateText("Status", panel.transform));
            PrivateMember.SetField(feedback, "_backIcon", CreateRect("BackIcon", feedback.transform));
            PrivateMember.SetField(feedback, "_nextIcon", CreateRect("NextIcon", feedback.transform));
            PrivateMember.SetField(feedback, "_backLabel", CreateText("BackLabel", feedback.transform));
            PrivateMember.SetField(feedback, "_nextLabel", CreateText("NextLabel", feedback.transform));
            Activate(feedback);
            return feedback;
        }

        /// <summary>Completes the screen's motions so nothing animates destroyed objects after the test.</summary>
        /// <param name="manager">The manager.</param>
        private static void CompleteAnimations(ResultScreenManager manager)
        {
            PrivateMember.GetField<MotionHandle>(manager, "_achievementRollAnim").TryComplete();
            PrivateMember.GetField<CompositeMotionHandle>(manager, "_judgeTextFadeAnims").Complete();
            PrivateMember.GetField<CompositeMotionHandle>(manager, "_clearMarkAnims").Complete();
            var dx = PrivateMember.GetField<DXScoreDisplayer>(manager, "_dxScoreDisplayer");
            PrivateMember.GetField<MotionHandle>(dx, "_slideBarAnim").TryComplete();
            PrivateMember.GetField<MotionHandle>(dx, "_scoreTextAnim").TryComplete();
        }

        /// <summary>Checks that a perfect game fills every field, saves the score and announces the rank.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Start_ShowsPerfectResultAndSavesScore()
        {
            InstallGame(GameMode.Normal, 100.6, JudgeRecords.Detail(
                tap: JudgeRecords.Info((JudgeGrade.Perfect, 10)),
                breakInfo: JudgeRecords.Info((JudgeGrade.Perfect, 2))), new[] { 16.6f, -16.6f, 33.3f });
            var manager = CreateScreen();

            Activate(manager);
            yield return null;
            CompleteAnimations(manager);
            yield return WaitUntil(() => manager.rank.text.Length > 0, 3f);

            Assert.That(manager.title.text, Is.EqualTo("Result Song"));
            Assert.That(manager.level.text, Is.EqualTo("13+"));
            Assert.That(manager.designer.text, Is.EqualTo("Designer4"));
            Assert.That(manager.omg.text, Is.EqualTo("您赢了"));
            Assert.That(manager.accHistory.text, Is.EqualTo($"{100.6:+0.0000;-0.0000;0}%"));
            Assert.That(manager.criticalCount.text, Is.EqualTo("12"));
            Assert.That(manager.missCount.text, Is.EqualTo("0"));
            Assert.That(manager.fastCount.text, Is.EqualTo("3"));
            Assert.That(manager.lateCount.text, Is.EqualTo("4"));
            Assert.That(manager.avgJudgeTime.text, Is.EqualTo($"{(16.6f - 16.6f + 33.3f) / 3f / MajEnv.FRAME_LENGTH_MSEC:F1}f"));
            Assert.That(manager.clearText.text, Is.EqualTo("AP+"));
            Assert.That(manager.accDX.text, Is.EqualTo((100.6d).ToString("F4") + "%"));
            Assert.That(manager.rank.text, Is.EqualTo("SSS+"));
            Assert.That(PrivateMember.GetField<Image>(manager, "_levelCircleDisplayer").color, Is.EqualTo(DifficultyColors()[4]));
            Assert.That(ScoreManager.GetScore(_song, ChartLevel.Master).PlayCount, Is.EqualTo(1));
            Assert.That(Sfx("bgm_result.mp3").PlayOneShotCount, Is.EqualTo(1));
            Assert.That(Sfx("SSS+.wav").PlayOneShotCount, Is.EqualTo(1));
            Assert.That(manager._noteJudgeDiffGraph.texture, Is.Not.Null);
            var feedback = PrivateMember.GetField<SongFeedbackPanel>(manager, "_feedbackPanel");
            Assert.That(feedback.IsAvailable, Is.False);
            Assert.That(feedback.IsOpen, Is.False);
        }

        /// <summary>Creates an online song whose endpoint has a sign-in method and answers through a stub handler.</summary>
        /// <param name="handler">The handler receiving every request of the endpoint.</param>
        /// <returns>The song, which has no level hash and therefore uses the legacy score route.</returns>
        private OnlineSongDetail CreateOnlineSong(ScoreUploadStubHandler handler)
        {
            var temporary = new TemporaryDirectory();
            AddCleanup(temporary.Dispose);
            var previousSessions = MajEnv.Online;
            var sessions = new OnlineSessions(_ => handler);
            PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.Online), sessions);
            AddCleanup(() =>
            {
                sessions.Dispose();
                PrivateMember.SetStaticProperty(typeof(MajEnv), nameof(MajEnv.Online), previousSessions);
            });
            // The stub server has no cover, so the screen shows the fallback cover.
            var sprites = new GameRuntime.SpriteAssets();
            PrivateMember.SetProperty(sprites, nameof(GameRuntime.SpriteAssets.EmptySongCover), CreateSprite("EmptyCover"));
            PrivateMember.SetProperty(GameRuntime.Instance, nameof(GameRuntime.Sprite), sprites);

            var endpoint = new ApiEndpoint { Name = "Test", Url = new Uri("https://majdataplay.test/api/") };
            // Without a profile the feedback panel stays closed, so the score is the only upload.
            sessions.GetContext(endpoint).SetAuthentication(NetAuthMethodOption.QRCode);
            var detail = new MajnetSongDetail
            {
                Id = Guid.NewGuid().ToString(),
                Title = "Online",
                Artist = "Artist",
                Designer = "Designer",
                Description = string.Empty,
                Levels = new[] { "1", "2", "3", "4", "13+" },
                Uploader = "Uploader",
                Hash = "majtest-result-online",
            };
            var cache = new OnlineChartCache(
                new ObjectStore(temporary.Directory.CreateDirectory("Objects"), temporary.Directory.CreateDirectory("Partials")),
                false);
            var song = new OnlineSongDetail(endpoint, detail, cache.CreateTransientRecord(endpoint, detail));
            AddCleanup(song.Dispose);
            return song;
        }

        /// <summary>Checks that the screen submits the play's judgments, style and recorded input together.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Start_UploadsScoreWithPlayback()
        {
            var handler = new ScoreUploadStubHandler();
            var song = CreateOnlineSong(handler);
            InstallGame(GameMode.Normal, 99, JudgeRecords.Detail(tap: JudgeRecords.Info((JudgeGrade.Perfect, 1))), Array.Empty<float>(),
                song, new Sdk.PlaybackRecord
                {
                    Frames = new[]
                    {
                        new Sdk.PlaybackFrame { Time = -0.1f, Delta = 0.016f },
                        new Sdk.PlaybackFrame { Time = 0.2f, Delta = 0.3f }
                    },
                    Records = new[]
                    {
                        new Sdk.PlaybackInput { InputId = 16, State = 1, FrameIndex = 0, PressTime = -0.109375f },
                        new Sdk.PlaybackInput { InputId = 16, State = 0, FrameIndex = 1 }
                    }
                });
            var manager = CreateScreen();

            Activate(manager);
            yield return WaitUntil(() => !handler.Bodies.IsEmpty && PrivateMember.GetField<Task>(manager, "_scoreSaveTask").IsCompleted);
            // The independent cover load must complete before teardown releases the test runtime.
            yield return WaitUntil(() => manager.coverImg.sprite == GameRuntime.Instance.Sprite.EmptySongCover);
            CompleteAnimations(manager);

            Assert.That(handler.Bodies, Has.Count.EqualTo(1));
            var expected = JArray.Parse(@"[
                { ""frame_index"": 0, ""input_id"": 16, ""state"": 1, ""press_time"": -0.109375 },
                { ""frame_index"": 1, ""input_id"": 16, ""state"": 0 }
            ]");
            handler.Bodies.TryPeek(out var body);
            var submitted = JObject.Parse(body!);
            Assert.That(submitted.ContainsKey("records"), Is.False);
            var playback = submitted["playback_record"]!;
            Assert.That((int?)playback["version"], Is.EqualTo(1));
            Assert.That((float?)playback["frames"]![0]!["time"], Is.EqualTo(-0.1f));
            Assert.That(JToken.DeepEquals(playback["records"], expected), Is.True, body);
            Assert.That((int?)submitted["judge_style"], Is.Zero);
            Assert.That((int?)submitted["detail"]!["tap"]!["perfect"], Is.EqualTo(1));
        }

        /// <summary>Checks the clear marks, ranks and failure message of non-perfect results.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Start_ShowsClearMarkAndRankPerResult()
        {
            var cases = new (double Dx, JudgeInfo Tap, JudgeInfo Break, string Clear, string Rank, string Omg)[]
            {
                (100.2, JudgeRecords.Info((JudgeGrade.Perfect, 3)), JudgeRecords.Info((JudgeGrade.FastPerfect2nd, 1)), "AP", "SSS", "您赢了"),
                (99.7, JudgeRecords.Info((JudgeGrade.FastGreat, 1)), JudgeRecords.Info(), "FC+", "SS+", "您赢了"),
                (99.2, JudgeRecords.Info((JudgeGrade.LateGood, 1)), JudgeRecords.Info(), "FC", "SS", "您赢了"),
                (98.1, JudgeRecords.Info((JudgeGrade.Miss, 1), (JudgeGrade.Perfect, 1)), JudgeRecords.Info(), string.Empty, "S+", "您赢了"),
                (97.1, JudgeRecords.Info((JudgeGrade.Miss, 1), (JudgeGrade.Perfect, 1)), JudgeRecords.Info(), string.Empty, "S", "您赢了"),
                (80, JudgeRecords.Info((JudgeGrade.Miss, 1)), JudgeRecords.Info(), string.Empty, string.Empty, "您输了"),
            };
            MajEnv.UserSettings.Judge.OffsetUnit = OffsetUnitOption.Second;
            foreach (var (dx, tap, breakInfo, clear, rank, omg) in cases)
            {
                InstallGame(GameMode.Normal, dx, JudgeRecords.Detail(tap: tap, breakInfo: breakInfo), Array.Empty<float>());
                var manager = CreateScreen();
                Activate(manager);
                yield return null;
                yield return null;
                yield return null;
                CompleteAnimations(manager);

                Assert.That(manager.clearText.text, Is.EqualTo(clear), $"DX {dx}");
                Assert.That(manager.rank.text, Is.EqualTo(rank), $"DX {dx}");
                Assert.That(manager.omg.text, Is.EqualTo(omg), $"DX {dx}");
                Assert.That(manager.avgJudgeTime.text, Is.EqualTo("0.000s"), $"DX {dx}");
                UnityEngine.Object.DestroyImmediate(manager.gameObject);
            }
        }

        /// <summary>Checks the frame unit with no judge differences and the classic history difference.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Start_ClassicModeAndEmptyDifferences()
        {
            MajEnv.UserSettings.Judge.Mode = JudgeModeOption.Classic;
            InstallGame(GameMode.Normal, 99, JudgeRecords.Detail(tap: JudgeRecords.Info((JudgeGrade.Perfect, 1))), Array.Empty<float>());
            var manager = CreateScreen();

            Activate(manager);
            yield return null;
            CompleteAnimations(manager);

            Assert.That(manager.avgJudgeTime.text, Is.EqualTo("0.0f"));
            Assert.That(manager.accHistory.text, Is.EqualTo($"{98d:+0.0000;-0.0000;0}%"));
            Assert.That(manager.accDX.text, Is.EqualTo((98d).ToString("F2") + "%"));
        }

        /// <summary>Starts a result screen with a controlled recorder and restores the previous one after the test.</summary>
        /// <param name="recorder">The recorder whose stop task controls the save status.</param>
        /// <param name="mode">The recording mode used by the game.</param>
        /// <returns>The active result screen.</returns>
        private ResultScreenManager StartRecordingScreen(GamePlayFakeRecorder recorder, RecordModeOption mode = RecordModeOption.FFmpeg)
        {
            var previousRecorder = PrivateMember.GetStaticField<object?>(typeof(Recorder), "s_recorder");
            AddCleanup(() => PrivateMember.SetStaticField(typeof(Recorder), "s_recorder", previousRecorder));
            MajEnv.SystemSettings.Common.RecordMode = mode;
            PrivateMember.SetStaticField(typeof(Recorder), "s_recorder", recorder);
            InstallGame(GameMode.Normal, 99, JudgeRecords.Detail(tap: JudgeRecords.Info((JudgeGrade.Perfect, 1))), Array.Empty<float>());
            var manager = CreateScreen();
            Activate(manager);
            return manager;
        }

        /// <summary>Starts a recording whose save is completed explicitly by the test.</summary>
        /// <returns>The result screen and the completion source for its pending file operation.</returns>
        private (ResultScreenManager Manager, TaskCompletionSource<bool> Save) StartPendingSave()
        {
            var save = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            AddCleanup(() => save.TrySetResult(true));
            var recorder = new GamePlayFakeRecorder { IsConnected = true, IsRecording = true, SaveCompletion = save.Task };
            return (StartRecordingScreen(recorder), save);
        }

        /// <summary>Checks that active frames and unrelated input continue while exit waits for the recording file.</summary>
        /// <returns>The delayed-save confirmation scenario.</returns>
        [UnityTest]
        public IEnumerator RecordingSave_KeepsUpdatingAndRequiresFreshConfirmation()
        {
            var (manager, save) = StartPendingSave();
            yield return null;
            CompleteAnimations(manager);
            var confirm = PrivateMember.GetField<ButtonAnimation>(manager, "_confirmBtnAnim");
            var status = manager.transform.Find("Indicators/RecordSave");
            Assert.That(status.gameObject.activeSelf, Is.False);
            yield return WaitUntil(() => !Recorder.IsRecording, 9f);
            Assert.That(Recorder.IsRecording, Is.False);
            Assert.That(confirm.Active, Is.False);
            Assert.That(status.gameObject.activeInHierarchy, Is.True);
            Assert.That(status.Find("Saving").gameObject.activeSelf, Is.True);
            Assert.That(status.Find("Success").gameObject.activeSelf, Is.False);
            var label = status.GetComponentInChildren<TextMeshProUGUI>();
            var initial = label.text;
            Assert.That(initial, Does.EndWith(" 0s"));
            var pulse = PrivateMember.GetField<MotionHandle>(status.GetComponent<RecordSaveIndicator>(), "_iconAnimHandle");
            Assert.That(pulse.IsActive(), Is.True);
            var frame = Time.frameCount;
            manager.Advance();
            InputSimulator.StepUntilButtonClickCompleted(ButtonZone.A4);
            yield return new WaitForSecondsRealtime(1.1f);
            Assert.That(Time.frameCount, Is.GreaterThan(frame));
            Assert.That(label.text, Is.Not.EqualTo(initial));
            Assert.That(PrivateMember.GetField<bool>(manager, "_isExited"), Is.False);
            Assert.That(PrivateMember.GetField<bool>(manager, "_isAllTaskFinished"), Is.False);
            Assert.That(confirm.Active, Is.False);
            save.SetResult(true);
            yield return WaitUntil(() => confirm.Active);
            yield return null;
            Assert.That(status.gameObject.activeSelf, Is.True);
            Assert.That(status.Find("Saving").gameObject.activeSelf, Is.False);
            Assert.That(status.Find("Success").gameObject.activeSelf, Is.True);
            Assert.That(label.text, Is.EqualTo("MAJTEXT_RECORDING_SAVED".i18n()));
            Assert.That(pulse.IsActive(), Is.False);
            Assert.That(confirm.Active, Is.True);
            Assert.That(PrivateMember.GetField<bool>(manager, "_isExited"), Is.False);
            ExpectSceneSwitch();
            InputSimulator.StepUntilButtonClickCompleted(ButtonZone.A4);
            yield return null;
            Assert.That(PrivateMember.GetField<bool>(manager, "_isExited"), Is.True);
        }

        /// <summary>Checks that even a synchronous save has a visible success state.</summary>
        /// <returns>The completed recording scenario.</returns>
        [UnityTest]
        public IEnumerator RecordingSave_ImmediateSuccess_ShowsCheckedDisk()
        {
            var manager = StartRecordingScreen(new GamePlayFakeRecorder { IsConnected = true, IsRecording = true });
            var confirm = PrivateMember.GetField<ButtonAnimation>(manager, "_confirmBtnAnim");
            yield return WaitUntil(() => confirm.Active, 9f);
            Assert.That(confirm.Active, Is.True);
            var status = manager.transform.Find("Indicators/RecordSave");
            Assert.That(status.Find("Success").gameObject.activeInHierarchy, Is.True);
            Assert.That(status.Find("Saving").gameObject.activeSelf, Is.False);
            Assert.That(status.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1f));
        }

        /// <summary>Checks that an idle recorder does not announce a nonexistent file.</summary>
        /// <returns>The idle recorder scenario.</returns>
        [UnityTest]
        public IEnumerator RecordingSave_NoCapture_LeavesIndicatorInactive()
        {
            var manager = StartRecordingScreen(new GamePlayFakeRecorder { IsConnected = true });
            var confirm = PrivateMember.GetField<ButtonAnimation>(manager, "_confirmBtnAnim");
            yield return WaitUntil(() => confirm.Active, 9f);
            Assert.That(confirm.Active, Is.True);
            Assert.That(manager.transform.Find("Indicators/RecordSave").gameObject.activeSelf, Is.False);
        }

        /// <summary>Checks that stopping OBS does not claim that a built-in recording was saved.</summary>
        /// <returns>The external recorder scenario.</returns>
        [UnityTest]
        public IEnumerator RecordingSave_ExternalRecorder_LeavesIndicatorInactive()
        {
            var recorder = new GamePlayFakeRecorder { IsConnected = true, IsRecording = true };
            var manager = StartRecordingScreen(recorder, RecordModeOption.OBSTrigger);
            var confirm = PrivateMember.GetField<ButtonAnimation>(manager, "_confirmBtnAnim");
            yield return WaitUntil(() => confirm.Active, 9f);
            Assert.That(confirm.Active, Is.True);
            Assert.That(recorder.IsRecording, Is.False);
            Assert.That(manager.transform.Find("Indicators/RecordSave").gameObject.activeSelf, Is.False);
        }

        /// <summary>Checks that a failed save shows a red disk and retains the notice after confirmation appears.</summary>
        /// <returns>The failed save scenario.</returns>
        [UnityTest]
        public IEnumerator RecordingSave_Failure_KeepsNoticeWithoutShowingSuccess()
        {
            var (manager, save) = StartPendingSave();
            var confirm = PrivateMember.GetField<ButtonAnimation>(manager, "_confirmBtnAnim");
            yield return WaitUntil(() => !Recorder.IsRecording, 9f);
            var status = manager.transform.Find("Indicators/RecordSave");
            var label = status.GetComponentInChildren<TextMeshProUGUI>();
            var icon = status.Find("Saving").GetComponent<SVGImage>();
            yield return WaitUntil(() => icon.canvasRenderer.GetAlpha() < 0.75f);
            Assert.That(icon.canvasRenderer.GetAlpha(), Is.LessThan(0.75f));
            // The save can fail just as the score status takes over the line.
            var score = manager.GetComponentInChildren<ScoreUploadIndicator>(true);
            score.SetSuccess();
            score.SetText("Score uploaded");
            var scoreGroup = score.GetComponent<CanvasGroup>();
            var recordGroup = status.GetComponent<CanvasGroup>();
            yield return WaitUntil(() => scoreGroup.alpha == 1f);
            Assert.That(scoreGroup.alpha, Is.EqualTo(1f));
            Assert.That(recordGroup.alpha, Is.Zero);
            save.SetException(new InvalidOperationException("Simulated save failure"));
            _ = save.Task.Exception;
            var failed = "MAJTEXT_RECORDING_SAVE_FAILED".i18n();
            yield return WaitUntil(() => label.text == failed);
            Assert.That(label.text, Is.EqualTo(failed));
            Assert.That(icon.color.r, Is.EqualTo(1f));
            Assert.That(icon.color.g, Is.LessThan(0.3f));
            Assert.That(icon.canvasRenderer.GetAlpha(), Is.EqualTo(1f));
            Assert.That(status.Find("Success").gameObject.activeSelf, Is.False);
            Assert.That(confirm.Active, Is.False);
            yield return WaitUntil(() => confirm.Active);
            Assert.That(confirm.Active, Is.True);
            Assert.That(label.text, Is.EqualTo(failed));
            Assert.That(recordGroup.alpha, Is.EqualTo(1f), "The failure must be visible before leaving is allowed.");
        }

        /// <summary>Checks that closing the screen releases the pulse and leaves the recording task alone.</summary>
        /// <returns>The screen destruction scenario.</returns>
        [UnityTest]
        public IEnumerator RecordingSave_DestroyScreen_CancelsOnlyTheIndicator()
        {
            var (manager, save) = StartPendingSave();
            var status = PrivateMember.GetField<RecordSaveIndicator>(manager, "_recordSaveIndicator");
            yield return WaitUntil(() => status.gameObject.activeSelf, 9f);
            var pulse = PrivateMember.GetField<MotionHandle>(status, "_iconAnimHandle");
            Assert.That(pulse.IsActive(), Is.True);

            UnityEngine.Object.DestroyImmediate(manager.gameObject);
            yield return null;
            Assert.That(pulse.IsActive(), Is.False);
            Assert.That(save.Task.IsCompleted, Is.False);
            save.SetResult(true);
            yield return null;
        }

        /// <summary>Checks that a press during saving cannot skip the entrance or trigger a delayed exit.</summary>
        /// <returns>The confirmation button coroutine.</returns>
        [UnityTest]
        public IEnumerator ConfirmButton_WaitsForSaveThenAnimatesFreshPress()
        {
            InstallGame(GameMode.Normal, 99, JudgeRecords.Detail(tap: JudgeRecords.Info((JudgeGrade.Perfect, 1))), Array.Empty<float>());
            var manager = CreateScreen();
            Activate(manager);
            yield return null;
            CompleteAnimations(manager);
            var confirm = PrivateMember.GetField<ButtonAnimation>(manager, "_confirmBtnAnim");
            var group = confirm.GetComponent<CanvasGroup>();
            Assert.That(confirm.Active, Is.False);
            Assert.That(group.alpha, Is.Zero);

            var save = new TaskCompletionSource<bool>();
            PrivateMember.SetField(manager, "_scoreSaveTask", save.Task);
            yield return WaitUntil(() => PrivateMember.GetField<bool>(manager, "_isInited"), 5f);
            Assert.That(PrivateMember.GetField<bool>(manager, "_isInited"), Is.True);
            Assert.That(confirm.Active, Is.False);
            InputSimulator.SetButton(ButtonZone.A4, true);
            InputSimulator.Step();
            save.SetResult(true);
            yield return WaitUntil(() => confirm.Active, 5f);
            Assert.That(confirm.Active, Is.True);
            yield return new WaitForSeconds(0.2f);
            Assert.That(group.alpha, Is.EqualTo(1f));
            Assert.That(confirm.transform.localScale, Is.EqualTo(Vector3.one));

            InputSimulator.SetButton(ButtonZone.A4, false);
            for (var i = 0; i < 5; i++)
            {
                InputSimulator.Step(0.1f);
            }
            Assert.That(PrivateMember.GetField<bool>(manager, "_isExited"), Is.False);

            InputSimulator.SetButton(ButtonZone.A4, true);
            InputSimulator.Step();
            yield return new WaitForSeconds(0.05f);
            Assert.That(confirm.transform.localScale.x, Is.LessThan(1f));
            InputSimulator.SetButton(ButtonZone.A4, false);
            InputSimulator.Step();
            yield return new WaitForSeconds(0.3f);
            Assert.That(confirm.transform.localScale, Is.EqualTo(Vector3.one));
        }

        /// <summary>Checks that once the save finishes, the favorite button works and the start button returns to the list.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Update_FavoriteAndLeaveForList()
        {
            InstallGame(GameMode.Normal, 99, JudgeRecords.Detail(tap: JudgeRecords.Info((JudgeGrade.Perfect, 1))), Array.Empty<float>());
            var manager = CreateScreen();
            Activate(manager);
            yield return null;
            CompleteAnimations(manager);
            yield return WaitUntil(() => PrivateMember.GetField<bool>(manager, "_isAllTaskFinished"), 8f);
            Assert.That(PrivateMember.GetField<bool>(manager, "_isAllTaskFinished"), Is.True);

            InputSimulator.SetButton(ButtonZone.A5, true);
            InputSimulator.Step();
            yield return null;
            InputSimulator.SetButton(ButtonZone.A5, false);
            InputSimulator.Step();
            Assert.That(SongStorage.IsInMyFavorites(_song), Is.True);

            ExpectSceneSwitch();
            InputSimulator.StepUntilButtonClickCompleted(ButtonZone.A4);
            yield return null;

            Assert.That(PrivateMember.GetField<bool>(manager, "_isExited"), Is.True);
            Assert.That(Sfx("bgm_result.mp3").StopCount, Is.EqualTo(1));
            var confirm = PrivateMember.GetField<ButtonAnimation>(manager, "_confirmBtnAnim");
            Assert.That(confirm.Active, Is.False);
            yield return new WaitForSeconds(0.2f);
            Assert.That(confirm.GetComponent<CanvasGroup>().alpha, Is.Zero);
        }

        /// <summary>Checks that the same-frame navigation gate blocks both the pre-update and post-update orderings.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Navigation_SameFrameDuplicateIsBlockedInBothOrders()
        {
            InstallGame(GameMode.Normal, 99, JudgeRecords.Detail(tap: JudgeRecords.Info((JudgeGrade.Perfect, 1))), Array.Empty<float>());
            var manager = CreateScreen();
            Activate(manager);
            yield return null;
            CompleteAnimations(manager);
            yield return WaitUntil(() => PrivateMember.GetField<bool>(manager, "_isAllTaskFinished"), 8f);
            Assert.That(SongStorage.IsInMyFavorites(_song), Is.False);

            InputSimulator.SetButton(ButtonZone.A5, true);
            InputSimulator.Step();
            Assert.That(SongStorage.IsInMyFavorites(_song), Is.True, "the input frame toggles the favorite");
            manager.BackOrFavorite();
            Assert.That(SongStorage.IsInMyFavorites(_song), Is.True, "a UI callback after the frame update is deduplicated");

            InputSimulator.SetButton(ButtonZone.A5, false);
            InputSimulator.Step();
            UiInputFrameClock.OnLateUpdate();
            manager.BackOrFavorite();
            Assert.That(SongStorage.IsInMyFavorites(_song), Is.False, "a UI callback before the next frame update runs");
            InputSimulator.SetButton(ButtonZone.A5, true);
            InputSimulator.Step();
            Assert.That(SongStorage.IsInMyFavorites(_song), Is.False, "the same input frame cannot repeat the navigation");
            InputSimulator.SetButton(ButtonZone.A5, false);
            InputSimulator.Step();
        }

        /// <summary>Checks the opening contact cannot confirm or vote in the newly focused panel.</summary>
        /// <returns>The result and panel transition coroutine.</returns>
        [UnityTest]
        public IEnumerator Feedback_CancelsPendingConfirmAndCapturesHeldContacts()
        {
            InstallGame(GameMode.Normal, 99, JudgeRecords.Detail(tap: JudgeRecords.Info((JudgeGrade.Perfect, 1))), Array.Empty<float>());
            var manager = CreateScreen();
            Activate(manager);
            yield return null;
            CompleteAnimations(manager);
            yield return WaitUntil(() => PrivateMember.GetField<bool>(manager, "_isAllTaskFinished"), 8f);
            var panel = PrivateMember.GetField<SongFeedbackPanel>(manager, "_feedbackPanel");
            var sender = PrivateMember.GetField<OnlineInteractionSender>(manager, "_onlineInteractionSender");
            PrivateMember.SetProperty(panel, nameof(SongFeedbackPanel.IsAvailable), true);
            PrivateMember.SetField(panel, "_loaded", true);
            PrivateMember.SetField(panel, "_canSend", true);

            InputSimulator.SetButton(ButtonZone.A4, true);
            InputSimulator.SetSensor(SensorArea.C, true);
            InputSimulator.Step();
            var confirm = PrivateMember.GetField<ButtonAnimation>(manager, "_confirmBtnAnim");
            Assert.That(confirm.Active, Is.True);
            manager.OpenFeedback();
            Assert.That(confirm.Active, Is.False);
            yield return WaitUntil(() => panel.IsOpen && !panel.IsBusy, 2f);
            Assert.That(panel.IsOpen, Is.True);
            Assert.That(confirm.Active, Is.True, "the submit button returns after the transition");
            Assert.That(sender.enabled, Is.True, "the modal owns input without disabling the upload component");
            for (var i = 0; i < 8; i++)
            {
                InputSimulator.Step(0.05f);
            }
            Assert.That(PrivateMember.GetField<bool>(manager, "_isExited"), Is.False);
            Assert.That(PrivateMember.GetField<int>(panel, "_vote"), Is.Zero);
            InputSimulator.SetButton(ButtonZone.A4, false);
            InputSimulator.SetSensor(SensorArea.C, false);
            InputSimulator.Step();
            InputSimulator.SetSensor(SensorArea.C, true);
            InputSimulator.Step();
            Assert.That(PrivateMember.GetField<int>(panel, "_vote"), Is.EqualTo(1));
            var comment = PrivateMember.GetField<TMP_InputField>(panel, "_commentInput");
            comment.text = "test";
            InputSimulator.SetSensor(SensorArea.A3, true);
            InputSimulator.Step();
            Assert.That(comment.text, Is.Empty);
            ExpectSceneSwitch();
            InputSimulator.SetButton(ButtonZone.A5, true);
            InputSimulator.Step();
            Assert.That(PrivateMember.GetField<bool>(manager, "_isExited"), Is.True);
        }

        /// <summary>Checks that the last song of a dan course leaves for the course summary.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Update_DanCourseEndLeavesForSummary()
        {
            InstallGame(GameMode.Dan, 99, JudgeRecords.Detail(tap: JudgeRecords.Info((JudgeGrade.Perfect, 1))), Array.Empty<float>());
            var manager = CreateScreen();
            Activate(manager);
            yield return null;
            CompleteAnimations(manager);
            yield return WaitUntil(() => PrivateMember.GetField<bool>(manager, "_isAllTaskFinished"), 8f);

            ExpectSceneSwitch();
            InputSimulator.StepUntilButtonClickCompleted(ButtonZone.A4);
            yield return null;

            Assert.That(PrivateMember.GetField<bool>(manager, "_isExited"), Is.True);
            Assert.That(Sfx("bgm_result.mp3").StopCount, Is.EqualTo(0));
        }
    }
}
