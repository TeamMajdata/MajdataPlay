using MajdataPlay.Collections;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes;
#if GODOT
using Godot;
using TextMeshProUGUI = MajdataPlay.GodotPlayer.SceneText;
#else
using TMPro;
using UnityEngine;
#endif

#nullable enable
namespace MajdataPlay
{
#if GODOT
    /// <summary>Publishes the original five-by-five judgment table to the converted sub-display.</summary>
    internal sealed class ResultsSubDisplayManager
#else
    public class ResultsSubDisplayManager : MonoBehaviour
#endif
    {
        public TextMeshProUGUI Note_Critical = null!;
        public TextMeshProUGUI Hold_Critical = null!;
        public TextMeshProUGUI Slide_Critical = null!;
        public TextMeshProUGUI Touch_Critical = null!;
        public TextMeshProUGUI Break_Critical = null!;
        public TextMeshProUGUI Note_Perfect = null!;
        public TextMeshProUGUI Hold_Perfect = null!;
        public TextMeshProUGUI Slide_Perfect = null!;
        public TextMeshProUGUI Touch_Perfect = null!;
        public TextMeshProUGUI Break_Perfect = null!;
        public TextMeshProUGUI Note_Great = null!;
        public TextMeshProUGUI Hold_Great = null!;
        public TextMeshProUGUI Slide_Great = null!;
        public TextMeshProUGUI Touch_Great = null!;
        public TextMeshProUGUI Break_Great = null!;
        public TextMeshProUGUI Note_Good = null!;
        public TextMeshProUGUI Hold_Good = null!;
        public TextMeshProUGUI Slide_Good = null!;
        public TextMeshProUGUI Touch_Good = null!;
        public TextMeshProUGUI Break_Good = null!;
        public TextMeshProUGUI Note_Miss = null!;
        public TextMeshProUGUI Hold_Miss = null!;
        public TextMeshProUGUI Slide_Miss = null!;
        public TextMeshProUGUI Touch_Miss = null!;
        public TextMeshProUGUI Break_Miss = null!;


#if GODOT
        /// <summary>Resolves all serialized result labels by their original field names.</summary>
        /// <param name="table">The exported NoteResult control.</param>
        internal ResultsSubDisplayManager(Control table)
        {
            Note_Critical = new TextMeshProUGUI(table.GetNode<Label>(nameof(Note_Critical)));
            Hold_Critical = new TextMeshProUGUI(table.GetNode<Label>(nameof(Hold_Critical)));
            Slide_Critical = new TextMeshProUGUI(table.GetNode<Label>(nameof(Slide_Critical)));
            Touch_Critical = new TextMeshProUGUI(table.GetNode<Label>(nameof(Touch_Critical)));
            Break_Critical = new TextMeshProUGUI(table.GetNode<Label>(nameof(Break_Critical)));
            Note_Perfect = new TextMeshProUGUI(table.GetNode<Label>(nameof(Note_Perfect)));
            Hold_Perfect = new TextMeshProUGUI(table.GetNode<Label>(nameof(Hold_Perfect)));
            Slide_Perfect = new TextMeshProUGUI(table.GetNode<Label>(nameof(Slide_Perfect)));
            Touch_Perfect = new TextMeshProUGUI(table.GetNode<Label>(nameof(Touch_Perfect)));
            Break_Perfect = new TextMeshProUGUI(table.GetNode<Label>(nameof(Break_Perfect)));
            Note_Great = new TextMeshProUGUI(table.GetNode<Label>(nameof(Note_Great)));
            Hold_Great = new TextMeshProUGUI(table.GetNode<Label>(nameof(Hold_Great)));
            Slide_Great = new TextMeshProUGUI(table.GetNode<Label>(nameof(Slide_Great)));
            Touch_Great = new TextMeshProUGUI(table.GetNode<Label>(nameof(Touch_Great)));
            Break_Great = new TextMeshProUGUI(table.GetNode<Label>(nameof(Break_Great)));
            Note_Good = new TextMeshProUGUI(table.GetNode<Label>(nameof(Note_Good)));
            Hold_Good = new TextMeshProUGUI(table.GetNode<Label>(nameof(Hold_Good)));
            Slide_Good = new TextMeshProUGUI(table.GetNode<Label>(nameof(Slide_Good)));
            Touch_Good = new TextMeshProUGUI(table.GetNode<Label>(nameof(Touch_Good)));
            Break_Good = new TextMeshProUGUI(table.GetNode<Label>(nameof(Break_Good)));
            Note_Miss = new TextMeshProUGUI(table.GetNode<Label>(nameof(Note_Miss)));
            Hold_Miss = new TextMeshProUGUI(table.GetNode<Label>(nameof(Hold_Miss)));
            Slide_Miss = new TextMeshProUGUI(table.GetNode<Label>(nameof(Slide_Miss)));
            Touch_Miss = new TextMeshProUGUI(table.GetNode<Label>(nameof(Touch_Miss)));
            Break_Miss = new TextMeshProUGUI(table.GetNode<Label>(nameof(Break_Miss)));
        }
#endif
        /// <summary>Displays the per-note judgments, splitting both noncritical break Perfect values.</summary>
        /// <param name="details">The completed round's judgment record.</param>
        public void SetJudgeDetail(JudgeDetail details)
        {
            var HoldJudgeInfo = JudgeDetail.UnpackJudgeRecord(details[ScoreNoteType.Hold]);
            var TouchJudgeInfo = JudgeDetail.UnpackJudgeRecord(details[ScoreNoteType.Touch]);
            var BreakJudgeInfo = JudgeDetail.UnpackJudgeRecord(details[ScoreNoteType.Break]);
            var SlideJudgeInfo = JudgeDetail.UnpackJudgeRecord(details[ScoreNoteType.Slide]);
            var NoteJudgeInfo = JudgeDetail.UnpackJudgeRecord(details[ScoreNoteType.Tap]);
            var breakJudgeRecord = details[ScoreNoteType.Break];
            var break2550Count = breakJudgeRecord[JudgeGrade.FastPerfect2nd] + breakJudgeRecord[JudgeGrade.LatePerfect2nd];
            var break2500Count = breakJudgeRecord[JudgeGrade.FastPerfect3rd] + breakJudgeRecord[JudgeGrade.LatePerfect3rd];
            string breakPerfectCountText;
            if ((break2550Count + break2500Count) == 0)
            {
                breakPerfectCountText = "0";
            }
            else
            {
                breakPerfectCountText = $"{break2550Count}+{break2500Count}";
            }
            Hold_Great.text = HoldJudgeInfo.Great.ToString();
            Hold_Miss.text = HoldJudgeInfo.Miss.ToString();
            Hold_Critical.text = HoldJudgeInfo.CriticalPerfect.ToString();
            Hold_Perfect.text = HoldJudgeInfo.Perfect.ToString();
            Hold_Good.text = HoldJudgeInfo.Good.ToString();
            Touch_Great.text = TouchJudgeInfo.Great.ToString();
            Touch_Miss.text = TouchJudgeInfo.Miss.ToString();
            Touch_Critical.text = TouchJudgeInfo.CriticalPerfect.ToString();
            Touch_Perfect.text = TouchJudgeInfo.Perfect.ToString();
            Touch_Good.text = TouchJudgeInfo.Good.ToString();
            Slide_Great.text = SlideJudgeInfo.Great.ToString();
            Slide_Miss.text = SlideJudgeInfo.Miss.ToString();
            Slide_Critical.text = SlideJudgeInfo.CriticalPerfect.ToString();
            Slide_Perfect.text = SlideJudgeInfo.Perfect.ToString();
            Slide_Good.text = SlideJudgeInfo.Good.ToString();
            Note_Great.text = NoteJudgeInfo.Great.ToString();
            Note_Miss.text = NoteJudgeInfo.Miss.ToString();
            Note_Critical.text = NoteJudgeInfo.CriticalPerfect.ToString();
            Note_Perfect.text = NoteJudgeInfo.Perfect.ToString();
            Note_Good.text = NoteJudgeInfo.Good.ToString();
            Break_Great.text = BreakJudgeInfo.Great.ToString();
            Break_Miss.text = BreakJudgeInfo.Miss.ToString();
            Break_Critical.text = BreakJudgeInfo.CriticalPerfect.ToString();
            Break_Perfect.text = breakPerfectCountText;
            Break_Good.text = BreakJudgeInfo.Good.ToString();


        }
        // Start is called once before the first execution of Update after the MonoBehaviour is created
#if !GODOT
        void Start()
        {

        }

        // Update is called once per frame
        void Update()
        {

        }
#endif
    }
}
