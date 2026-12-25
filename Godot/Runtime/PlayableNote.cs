#nullable enable
using MajdataPlay.IO;
using MajdataPlay.Game.Notes;
using MajdataPlay.Scenes.Game.Buffers;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Scenes.Game.Notes.Touch;
using MajdataPlay.Scenes.Game.Parsing;
using MajdataPlay.Scenes.Game.Utils;
using MajdataPlay.Settings;
using MajSimai;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Displays a pooled source note using the converted Godot playfield.</summary>
    internal sealed class PlayableNote : IDisposable
    {
        /// <summary>The unmodified MajSimai note for this object.</summary>
        internal SimaiNote Source { get; private set; } = null!;

        /// <summary>Gets the mapped physical lane for ring notes and slide starts.</summary>
        internal int Lane { get; private set; }

        /// <summary>Gets the per-round audio dispatcher after the loader builds its schedule.</summary>
        internal NoteAudioManager Sounds => _owner.Sounds;

        /// <summary>Owner of the active bindings.</summary>
        private readonly NotePlayback _owner;

        /// <summary>The original note behaviour retained for this pool slot.</summary>
        private readonly NoteDrop _head;

        /// <summary>Gets the original ring sprite or touch point renderer.</summary>
        internal NoteSprite Body { get; } = new();

        /// <summary>Gets the original EX sprite renderer.</summary>
        internal NoteSprite Overlay { get; } = new();

        /// <summary>Gets the radial guide sprite.</summary>
        internal NoteSprite Guide { get; } = new();

        /// <summary>Gets the hold endpoint, touch timing border or touch hold progress ring.</summary>
        internal NoteSprite End { get; } = new();

        /// <summary>Gets or sets the spin accumulated by the source tap callback, in degrees.</summary>
        internal float Spin { get; set; }

        /// <summary>Clears the source renderer states before a pool slot is reused.</summary>
        internal void ResetRenderers()
        {
            Spin = 0;
            Body.enabled = false;
            Overlay.enabled = false;
            Guide.enabled = false;
            End.enabled = false;
        }

        /// <summary>Gets the sensor border controller shared by both touch types.</summary>
        internal MultTouchHandler TouchHandler => _owner.TouchHandler;

        /// <summary>Gets the four source fan sprites for touch notes.</summary>
        internal NoteSprite[] Fans { get; } = Array.Empty<NoteSprite>();

        /// <summary>Gets or sets the value of the touch hold radial mask.</summary>
        internal float Progress { get; set; }

        /// <summary>Number of original paths represented by a folded slide.</summary>
        private readonly int _multiple;

        /// <summary>The note's arrival time in the audio clock.</summary>
        internal float Timing { get; set; }

        /// <summary>The sensor assigned by NoteHelper.</summary>
        public SensorArea SensorPos { get; private set; }

        /// <summary>Gets whether the source loader treats this as a simultaneous note.</summary>
        internal bool IsEach { get; set; }

        /// <summary>Identifies a held touch independently of the sensor currently under the pointer.</summary>
        internal int InstanceId { get; }

        /// <summary>The optional ring button for tap and hold heads.</summary>
        internal ButtonZone? Button { get; private set; }

        /// <summary>Gets the pose of the result child in the source Wi-Fi prefab.</summary>
        internal Godot.Vector3 WifiResult => _owner.WifiResult;

        /// <summary>Gets the slide path and input buffers for this note.</summary>
        internal SlidePlayback? Slide { get; }

        /// <summary>Gets the chart-adjusted movement speed.</summary>
        internal float Speed { get; set; }

        /// <summary>Gets the signed head difference in milliseconds.</summary>
        internal float Diff { get; private set; }

        /// <summary>Gets the head grade or final result once available.</summary>
        internal JudgeGrade? Grade { get; private set; }

        /// <summary>Gets whether the note has submitted its result.</summary>
        internal bool Finished { get; private set; }

        /// <summary>Allocates one reusable ring or touch view.</summary>
        /// <param name="owner">Owner of the active notes.</param>
        /// <param name="behaviour">The controller occupying this slot for the entire round.</param>
        internal PlayableNote(NotePlayback owner, NoteDrop behaviour)
        {
            _head = behaviour;
            if (behaviour is TouchDrop or TouchHoldDrop)
            {
                Fans = new NoteSprite[4];
                for (var i = 0; i < Fans.Length; i++)
                {
                    Fans[i] = new NoteSprite();
                }
            }
            _owner = owner;
            InstanceId = owner.AllocateSlot();
            _multiple = 1;
        }

        /// <summary>Retains a source slide until its own appearance queue activates it.</summary>
        /// <param name="owner">Owner of all rented path tables.</param>
        /// <param name="folded">Chart path with its original multiplicity.</param>
        /// <param name="slide">The geometry and queue prepared by the original loader.</param>
        internal PlayableNote(NotePlayback owner, in NoteLoader.FoldedSimaiNote folded, SlidePlayback slide)
        {
            _owner = owner;
            Source = folded.Note;
            _multiple = folded.Count;
            Slide = slide;
            _head = slide.Behaviour;
            _head.Attach(owner, this);
        }

        /// <summary>Activates a path after the source loader has assigned all chart attributes.</summary>
        internal void ActivateSlide()
        {
            var behaviour = Slide!.Behaviour;
            Lane = behaviour.StartPos;
            Timing = behaviour.Timing;
            Speed = behaviour.Speed;
            IsEach = behaviour.IsEach;
            _owner.Activate(this);
        }

        /// <summary>Resets per-note state when the original pool activates a view.</summary>
        /// <param name="pool">Chart metadata of the new occupant.</param>
        internal void Bind(NotePoolingInfo pool)
        {
            Finished = false;
            Diff = 0;
            Grade = null;
            Source = pool.Source;
            Timing = pool.Timing;
            Speed = pool.Speed;
            IsEach = pool.IsEach;
            if (pool is ITouchGroupInfoProvider member)
            {
                SensorPos = member.SensorPos;
            }
            else
            {
                Lane = pool.StartPos;
                SensorPos = (SensorArea)(Lane - 1);
                Button = (ButtonZone)SensorPos;
            }
            _owner.Activate(this);
        }

        /// <summary>Creates the shared judgment record for the sound and score controllers.</summary>
        /// <returns>The source grade, offset and note flags.</returns>
        internal NoteJudgeResult Result()
        {
            return new NoteJudgeResult
            {
                Grade = Grade!.Value,
                Diff = Diff,
                IsBreak = Source.IsBreak,
                IsEX = Source.IsEx,
                IsMine = Source.IsMine
            };
        }

        /// <summary>Plays the source hold head without consuming a score slot or ending the body.</summary>
        /// <param name="result">The source head judgment.</param>
        internal void DisplayHead(in NoteJudgeResult result)
        {
            Grade = result.Grade;
            Diff = result.Diff;
            PlayerSession.Instance.NoteEffects?.Judgments?.Show(this, _owner.Seconds);
        }

        /// <summary>Retires a view after the original note has submitted its score.</summary>
        /// <param name="result">Result supplied by the original note behaviour.</param>
        internal void Complete(in NoteJudgeResult result)
        {
            Grade = result.Grade;
            Diff = result.Diff;
            if (Godot.OS.IsStdOutVerbose() && Source != null)
            {
                Godot.GD.Print($"[Judgment] {_owner.Seconds:F3} {Timing:F3} {Source.Type} {SensorPos} {Grade} {Diff:F1} x{_multiple}");
            }
            Finished = true;
            _owner.Retire(this, _head);
        }

        /// <summary>Detaches a non-final segment without reporting a second result.</summary>
        internal void HideSegment()
        {
            Finished = true;
            _owner.Retire(this, _head);
        }

        /// <summary>Releases rented slide tables when a round ends or is abandoned.</summary>
        public void Dispose()
        {
            Slide?.Dispose();
        }
    }
}
