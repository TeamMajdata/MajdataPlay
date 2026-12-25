#nullable enable
using Godot;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Settings;
using MajdataPlay.TestScenes.SlideTest;
using MajSimai;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Hosts the original slide test manager on the converted SlideTest scene.</summary>
    public sealed partial class SlideTestScene : Node
    {
        /// <summary>Gets or sets where the slides come from.</summary>
        [Export]
        internal SlideTestSource Source { get; set; }

        /// <summary>Gets or sets the simai notes of the Simai source.</summary>
        [Export(PropertyHint.MultilineText)]
        public string Simai { get; set; } = string.Empty;

        /// <summary>Gets or sets whether simai slides are translated into slide code instead of using the slide prefabs.</summary>
        [Export]
        public bool IsSimaiSlideTranslated { get; set; }

        /// <summary>Gets or sets how the arrows of translated connection slides are placed.</summary>
        [Export]
        public SlidePathStyle SlidePathStyle { get; set; }

        /// <summary>Gets or sets the slide code of the SlideCode source.</summary>
        [Export]
        public string SlideCode { get; set; } = string.Empty;

        /// <summary>Gets or sets the predefined table of the PredefinedTable source.</summary>
        [Export]
        public string TableName { get; set; } = string.Empty;

        /// <summary>Gets or sets the key where the predefined table shape starts.</summary>
        [Export(PropertyHint.Range, "1,8")]
        public int StartKey { get; set; }

        /// <summary>Gets or sets whether the predefined table shape is mirrored.</summary>
        [Export]
        public bool IsMirrored { get; set; }

        /// <summary>Gets or sets the simai duration appended to slide code and predefined tables.</summary>
        [Export]
        public string Duration { get; set; } = string.Empty;

        /// <summary>Gets or sets the tempo of the generated chart.</summary>
        [Export(PropertyHint.Range, "1,1000,0.001,or_greater,hide_control")]
        public float Bpm { get; set; }

        /// <summary>Gets or sets the seconds before the note when the clock starts.</summary>
        [Export(PropertyHint.Range, "0,1000,0.001,or_greater,hide_control")]
        public float LeadInSec { get; set; }

        /// <summary>Gets or sets the seconds the clock keeps running after the last note ends.</summary>
        [Export(PropertyHint.Range, "0,1000,0.001,or_greater,hide_control")]
        public float TailSec { get; set; }

        /// <summary>Gets or sets how fast the clock runs compared with real time.</summary>
        [Export(PropertyHint.Range, "0.05,2,0.001")]
        public float PlaybackSpeed { get; set; }

        /// <summary>Gets or sets the autoplay mode used by the next generation.</summary>
        [Export]
        public AutoplayModeOption Autoplay { get; set; }

        /// <summary>Gets or sets whether the chart is generated again after its end.</summary>
        [Export]
        public bool IsLooping { get; set; }

        /// <summary>Gets or sets whether the chart is generated when the scene starts.</summary>
        [Export]
        public bool IsGeneratingOnStart { get; set; }

        /// <summary>Gets or sets the control shown while the chart loads.</summary>
        [Export]
        public Control? LoadingIndicator { get; set; }

        /// <summary>Gets the lifetime of this scene and its pending generations.</summary>
        internal CancellationToken Lifetime { get; private set; }

#if DEBUG
        /// <summary>Gets the state name of the original test clock.</summary>
        public string State => _manager.State.ToString();

        /// <summary>Gets the chart time of this frame in seconds.</summary>
        public float Seconds => _manager.ThisFrameSec;

        /// <summary>Gets the chart length including the tail in seconds.</summary>
        public float Length => _manager.AudioLength;

        /// <summary>Gets the chart text of the latest generation.</summary>
        public string Fumen => _manager.Fumen;

        /// <summary>Gets the error of the latest generation.</summary>
        public string LastError => _manager.LastError;

        /// <summary>Gets the number of judged notes of the current chart.</summary>
        public long JudgedCount => _playback?.Counter.JudgeStats.TotalJudgedCount ?? 0;
#endif

        /// <summary>Source of the scene lifetime.</summary>
        private readonly CancellationTokenSource _lifetime = new();

        /// <summary>The original slide test controller.</summary>
        private SlideTestManager _manager = null!;

        /// <summary>Converted note pools.</summary>
        private Playfield _field = null!;

        /// <summary>Converted note audio channel owner.</summary>
        private AudioStreamPlayer _player = null!;

        /// <summary>Time section shared with the game canvas.</summary>
        private TimeDisplayer _time = null!;

        /// <summary>The note controllers of the generated chart.</summary>
        private NotePlayback? _playback;

        /// <summary>Real time of the judgment animations, which ignore the pause and speed of the test clock.</summary>
        private float _effectSeconds;

        /// <summary>Binds the converted game canvas and starts the original manager.</summary>
        public override void _Ready()
        {
            PlayerSession.Instance.Enter(this);
            Lifetime = _lifetime.Token;
            _field = GetNode<Playfield>("Notes");
            _field.Hide();
            _player = GetNode<AudioStreamPlayer>("NoteAudioManager");
            _time = new TimeDisplayer(GetNode<Control>("CanvasTemplate/Sub_Display/Dynamic/Time"));
            var board = GetNode<Control>("CanvasTemplate/Sub_Display/Static");
            board.GetNode<Control>("BG").Hide();
            _ = new RecorderStatusDisplayer(board.GetNode<TextureRect>("Indicators/RecorderStateDisplayer"));
            ChartDisplay.HidePreview(board.GetNode<Control>("ChartAnalyzer"));
            _manager = new SlideTestManager(this);
            _manager.Start();
#if TOOLS
            EngineDebugger.RegisterMessageCapture("slide_test", Callable.From<string, Godot.Collections.Array, bool>(OnDebuggerMessage));
#endif
        }

        /// <summary>Clears the picture and video as BGManager does before a chart has a background.</summary>
        internal void ClearBackground()
        {
            var background = GetNode<Control>("CanvasTemplate/Main_Display/Background");
            background.GetNode<Control>("VideoRenderer").Hide();
            background.GetNode<TextureRect>("Cover").Texture = null;
        }

        /// <summary>Replaces the note controllers, which keep the state of the one chart they load.</summary>
        /// <param name="chart">The chart built by the original manager.</param>
        /// <param name="length">The chart length including the tail in seconds.</param>
        /// <param name="mods">The user modifiers with the autoplay mode of this scene.</param>
        /// <param name="style">The arrow placement of translated connection slides.</param>
        /// <param name="isTranslated">Whether simai slides are translated into slide code.</param>
        /// <returns>Completion of the note and effect binding.</returns>
        /// <exception cref="OperationCanceledException">The scene closed during loading.</exception>
        internal async Task LoadNotesAsync(SimaiChart chart, float length, GameModInfo mods, SlidePathStyle style, bool isTranslated)
        {
            ChartDisplay.Bind(GetNode<TextureRect>("CanvasTemplate/Sub_Display/Static/ChartAnalyzer/Graph"), chart, 0, length);
            _playback?.Dispose();
            _playback = new NotePlayback(_field, _player, mods, null);
            _playback.Counter.BindDisplay(this, default, false);
            await _playback.LoadAsync(chart, 0, Lifetime, slidePathStyle: style, isSimaiSlideTranslated: isTranslated);
        }

        /// <summary>Publishes one frame of the test clock to the time section and the note controllers.</summary>
        /// <param name="seconds">The chart time in seconds.</param>
        /// <param name="length">The chart length including the tail in seconds.</param>
        internal void Display(float seconds, float length)
        {
            _time.OnPreUpdate(seconds, length);
            _playback!.Update(seconds, length);
        }

        /// <summary>Continues the judgment effects while the test clock is paused.</summary>
        internal void UpdateEffects()
        {
            _playback!.UpdateEffects();
        }

        /// <summary>Lists the slides of the generated chart.</summary>
        /// <returns>The slide controllers in creation order.</returns>
        internal SlideBase[] FindSlides()
        {
            return _playback?.FindSlides() ?? Array.Empty<SlideBase>();
        }

        /// <summary>Generates the chart from the current settings.</summary>
        public void Generate()
        {
            _manager.Generate();
        }

        /// <summary>Pauses or resumes the test clock.</summary>
        public void TogglePause()
        {
            _manager.TogglePause();
        }

        /// <summary>Pauses the clock and advances it by whole game frames.</summary>
        /// <param name="frameCount">The number of frames to advance.</param>
        public void StepFrames(int frameCount)
        {
            _manager.StepFrames(frameCount);
        }

        /// <summary>Runs the update messages of the original manager.</summary>
        /// <param name="delta">Elapsed engine time in seconds.</param>
        public override void _Process(double delta)
        {
            _effectSeconds += MajTimeline.DeltaTime;
            if (_playback != null)
            {
                _playback.EffectSeconds = _effectSeconds;
            }
            _manager.Update();
            _manager.LateUpdate();
#if TOOLS
            SendStatus();
#endif
        }

        /// <summary>Releases the note controllers and cancels a pending generation.</summary>
        public override void _ExitTree()
        {
#if TOOLS
            EngineDebugger.UnregisterMessageCapture("slide_test");
#endif
            _lifetime.Cancel();
            _lifetime.Dispose();
            _playback?.Dispose();
            _time.Dispose();
        }

#if TOOLS
        /// <summary>Handles the buttons of the editor counterpart of SlideTestManagerInspector.</summary>
        /// <param name="message">The button action without its capture prefix.</param>
        /// <param name="data">The table name or the number of frames.</param>
        /// <returns>Whether the action is known.</returns>
        private bool OnDebuggerMessage(string message, Godot.Collections.Array data)
        {
            switch (message)
            {
                case "generate":
                    Generate();
                    return true;
                case "generate_table":
                    Source = SlideTestSource.PredefinedTable;
                    TableName = data[0].AsString();
                    Generate();
                    return true;
                case "toggle_pause":
                    TogglePause();
                    return true;
                case "step":
                    StepFrames(data[0].AsInt32());
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Sends the clock and slides that the Unity inspector draws in Play Mode.</summary>
        private void SendStatus()
        {
            if (!EngineDebugger.IsActive())
            {
                return;
            }
            var slides = new Godot.Collections.Array<string>();
            foreach (var slide in _manager.FindSlides())
            {
                slides.Add($"{slide.GetType().Name} {SlideTestManager.DescribeShape(slide)}");
            }
            using var tables = Variant.From(SlideTestManager.GetTableNames());
            using var status = new Godot.Collections.Array
            {
                _manager.State.ToString(), _manager.IsStart, _manager.ThisFrameSec, _manager.AudioLength, _manager.EndSec,
                _manager.Fumen, _manager.LastError, slides, tables
            };
            EngineDebugger.SendMessage("slide_test:status", status);
        }
#endif
    }
}
