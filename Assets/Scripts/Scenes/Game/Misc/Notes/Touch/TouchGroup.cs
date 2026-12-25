using System;
using System.Collections.Generic;

#nullable enable
namespace MajdataPlay.Scenes.Game.Notes.Touch
{
    public sealed class TouchGroup
    {
        public float Percent
        {
            get
            {
                if (Members.Length == 0)
                {
                    return 0f;
                }
                return _results.Count / (float)Members.Length;
            }
        }
        public JudgeGrade? JudgeResult
        {
            get => _judgeResult;
            set
            {
                if (Percent > 0.5f)
                {
                    return;
                }
                else
                {
                    _judgeResult = value;
                }
            }
        }
        public float JudgeDiff { get; set; } = 0;
        public object[] Members { get; set; } = Array.Empty<IStatefulNote>();
        List<JudgeGrade> _results = new();

        /// <summary>Gets the shared head grade when a majority of adjacent touches have registered.</summary>
        internal JudgeGrade? SharedGrade => Percent > 0.5f ? JudgeResult : null;

        /// <summary>Records the successful head that contributes to this group's grade and timing.</summary>
        /// <param name="result">The grade received by the touched member.</param>
        /// <param name="difference">The head's signed offset in milliseconds.</param>
        internal void RegisterHead(JudgeGrade result, float difference)
        {
            if (!result.IsMissOrTooFast())
            {
                JudgeResult = result;
                JudgeDiff = difference;
                RegisterResult(result);
            }
        }

        public void RegisterResult(in JudgeGrade result)
        {
            if (result.IsMissOrTooFast())
            {
                return;
            }
            _results.Add(result);
        }

        JudgeGrade? _judgeResult = null;
    }
}
