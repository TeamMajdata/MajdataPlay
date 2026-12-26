using MajdataPlay.Collections;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Settings;
using System;

#nullable enable
namespace MajdataPlay
{
    public readonly struct GameResult
    {
        public Accurate Acc { get; init; }
        public ISongDetail SongDetail { get; init; }
        public JudgeDetail JudgeRecord { get; init; }

        /// <summary>Gets the judgment style applied to this play, or null if it was not recorded.</summary>
        public JudgeStyleOption? JudgeStyle { get; init; }

        public ChartLevel Level { get; init; }
        public long Fast { get; init; }
        public long Late { get; init; }
        public long DXScore { get; init; }
        public long TotalDXScore { get; init; }
        public ComboState ComboState { get; init; }
        public ReadOnlyMemory<float> NoteJudgeDiffs { get; init; }

        /// <summary>Gets the input events of the play ordered by time, or null without a complete recording.</summary>
        public ReadOnlyMemory<InputRecord>? InputRecords { get; init; }
    }
}
