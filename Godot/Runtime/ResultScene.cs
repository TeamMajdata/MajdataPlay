#nullable enable
using Godot;
using MajdataPlay.Collections;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Result;
using MajdataPlay.Scenes.Result.Components;
using MajdataPlay.Scenes.Result.Components.Indicators;
using MajdataPlay.Scenes.List;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Renders the original GameResult in the converted result displays.</summary>
    public sealed partial class ResultScene : Node
    {
        /// <summary>Input, feedback transitions and course advancement from the original result manager.</summary>
        private ResultScreenManager _manager = null!;

        /// <summary>Gets Unity's converted confirmation button.</summary>
        internal Control Confirmation => _confirm;

        /// <summary>Gets the original favorite action on this screen.</summary>
        internal FavoriteAdder Favorite => _favorite;

        /// <summary>Gets the original feedback controller.</summary>
        internal SongFeedbackPanel Feedback => _feedback;

        /// <summary>Gets the original score upload overlay.</summary>
        internal OnlineInteractionSender Sender => _sender;

        /// <summary>The primary Unity canvas.</summary>
        private const string Main = "CanvasTemplate/Main_Display/";

        /// <summary>Feedback for the current completed online chart.</summary>
        private SongFeedbackPanel _feedback = null!;

        /// <summary>Account display tied to the selected song's endpoint.</summary>
        private UserInfoDisplayer _profile = null!;

        /// <summary>Source score submission controller.</summary>
        private OnlineInteractionSender _sender = null!;

        /// <summary>Source confirmation control disabled until the score is stored.</summary>
        private Control _confirm = null!;

        /// <summary>Gets the source disk icon and the recording status text.</summary>
        internal RecordSaveIndicator RecordingStatus { get; private set; } = null!;

        /// <summary>Original fade and rotation schedule for active status groups.</summary>
        private ResultIndicatorCarousel _indicators = null!;

        /// <summary>Lifetime of the result controls, independent of the recorder worker.</summary>
        private readonly CancellationTokenSource _lifetime = new();

        /// <summary>Source delay, save operation and confirmation gate.</summary>
        private Task _completion = Task.CompletedTask;

        /// <summary>Outstanding first-play feedback availability request.</summary>
        private Task _pending = Task.CompletedTask;

        /// <summary>Source favorite action for the current result.</summary>
        private readonly FavoriteAdder _favorite = new();

        /// <summary>Fills the result screen with the completed round's immutable judgment record.</summary>
        public override void _Ready()
        {
            var session = PlayerSession.Instance;
            session.Enter(this);
            var round = session.Round;
            var result = round?.GetLastResult() ?? default;
            if (round == null || result.SongDetail is not ISongDetail song)
            {
                SetProcess(false);
                Callable.From(() => session.Switch(MajScenes.Title)).CallDeferred();
                return;
            }
            var indicators = GetNode<Control>(Main + "Indicators");
            _indicators = new ResultIndicatorCarousel(indicators);
            RecordingStatus = new RecordSaveIndicator(indicators.GetNode<Control>("RecordSave"), _indicators);
            indicators.GetNode<Control>("Mod").SetActive(MajEnv.SystemSettings.Mod.IsAnyModActive());
            _confirm = GetNode<Control>(Main + "Buttons/Button4");
            _confirm.Hide();
            _sender = new OnlineInteractionSender(new ScoreUploadIndicator(GetNode<Control>(Main + "Indicators/ScoreUpload")));
            _profile = new UserInfoDisplayer(GetNode<Control>(Main + "UserInfo"));
            _feedback = new SongFeedbackPanel(GetNode<Control>("CanvasTemplate/Main_Display"));
            _manager = new ResultScreenManager(this);
            _pending = _manager.Present(_profile);
            ShowFavorite();
            _completion = _manager.WaitForCompletionAsync(result, _lifetime.Token);
            var total = JudgeDetail.UnpackJudgeRecord(result.JudgeRecord.TotalJudgeInfo);
            GD.Print($"[Result] {song.Title} {round.CurrentLevel} CP={total.CriticalPerfect} P={total.Perfect} " +
                     $"Great={total.Great} Good={total.Good} Miss={total.Miss} " +
                     $"DX={result.DXScore}/{result.TotalDXScore} Accuracy={result.Acc.DX:F4}%");
        }

        /// <summary>Plays the source achievement, judgment row and clear mark tweens.</summary>
        /// <param name="output">The converted SongResult canvas.</param>
        /// <param name="rate">Achievement in the selected score mode.</param>
        /// <param name="classic">Whether to show the classic score precision.</param>
        internal void AnimateResult(Control output, double rate, bool classic)
        {
            const float duration = ResultScreenManager.ACHIEVEMENT_ROLL_DURATION_SEC;
            var accuracy = output.GetNode<Label>("Acc/Current");
            accuracy.Text = ResultScreenManager.FormatAchievement(0, classic);
            var roll = CreateTween().SetParallel().SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Quart);
            roll.TweenMethod(Callable.From<double>(value =>
            {
                accuracy.Text = ResultScreenManager.FormatAchievement(value, classic);
            }), 0d, rate, duration);
            foreach (var group in new[] { "Text", "Count" })
            {
                var index = 0;
                foreach (var item in output.GetNode("JudgmentDetail/" + group).GetChildren())
                {
                    if (item is Label row)
                    {
                        var interval = ResultScreenManager.RowFadeDuration;
                        row.Modulate = new Color(row.Modulate, 0);
                        roll.TweenProperty(row, "modulate:a", 1f, interval)
                            .SetDelay(interval * index++).SetTrans(Tween.TransitionType.Quad);
                    }
                }
            }
            var clear = output.GetNode<Label>("ClearMark");
            if (clear.Text.Length != 0)
            {
                var scale = clear.Scale;
                clear.Scale *= ResultScreenManager.StartScale;
                clear.Modulate = new Color(clear.Modulate, 0);
                const float appear = ResultScreenManager.CLEAR_MARK_APPEAR_DURATION_SEC;
                roll.TweenProperty(clear, "scale", scale, appear).SetDelay(duration).SetTrans(Tween.TransitionType.Back);
                roll.TweenProperty(clear, "modulate:a", 1f, appear).SetDelay(duration).SetTrans(Tween.TransitionType.Quad);
            }
        }

        /// <summary>Restores the favorite artwork captured from the result scene.</summary>
        internal void ShowFavorite()
        {
            var icon = GetNode<TextureRect>(Main + "Buttons/Button5/Image");
            var name = _favorite.IsFavorite ? "remove_icon" : "add_icon";
            icon.Texture = icon.GetMeta(name).As<Texture2D>();
        }

        /// <summary>Observes save completion before enabling the original navigation controller.</summary>
        /// <param name="delta">Elapsed result display time in seconds.</param>
        public override void _Process(double delta)
        {
            _profile.Update();
            _indicators.Advance(SceneTiming.LimitDelta(delta));
            if (_pending.Exception != null)
            {
                Diagnostics.MajDebug.LogWarning(nameof(ResultScene), $"Account request failed ({_pending.Exception.GetBaseException().GetType().Name}).");
                _pending = Task.CompletedTask;
            }
            if (_completion.Exception is { } error)
            {
                Diagnostics.MajDebug.LogError(nameof(ResultScene), $"Confirmation failed. {error.GetBaseException()}");
                _completion = Task.CompletedTask;
            }
        }

        /// <summary>Stops pending account work when the canvas leaves the scene tree.</summary>
        public override void _ExitTree()
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            _manager?.Dispose();
            _feedback?.Dispose();
            _sender?.Dispose();
        }
    }
}
