using MajdataPlay.Scenes.Game;
using MajdataPlay.Settings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
#if GODOT
using Godot;
using MajdataPlay.GodotPlayer;
#nullable enable
#else
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;

#endif
namespace MajdataPlay.Scenes.List
{
#if GODOT
    /// <summary>Displays the original level score on the converted selection panel.</summary>
    internal sealed class MaiScoreDisplayer
    {
        /// <summary>Root hidden while the original level has no score.</summary>
        private readonly Control _panel;

        /// <summary>Achievement percentage label.</summary>
        private readonly SceneText _archieveRate;

        /// <summary>Frame for the original clear mark.</summary>
        private readonly Control _APbg;

        /// <summary>Combo mark label.</summary>
        private readonly SceneText _clearMark;

        /// <summary>Rank label.</summary>
        private readonly SceneText _rank;

        /// <summary>Resolves the converted score fields.</summary>
        /// <param name="panel">The score panel from the original list canvas.</param>
        internal MaiScoreDisplayer(Control panel)
        {
            _panel = panel;
            _archieveRate = new SceneText(panel.GetNode<Label>("Rate"));
            _APbg = panel.GetNode<Control>("AP");
            _clearMark = new SceneText(_APbg.GetNode<Label>("Rate (1)"));
            _rank = new SceneText(panel.GetNode<Label>("Rank"));
        }
#else
    public class MaiScoreDisplayer : MonoBehaviour
    {
        [SerializeField]
        [FormerlySerializedAs("archieveRate")]
        TextMeshProUGUI _archieveRate;

        [SerializeField]
        [FormerlySerializedAs("apbg")]
        GameObject _APbg;

        [SerializeField]
        [FormerlySerializedAs("clearMark")]
        TextMeshProUGUI _clearMark;

        [SerializeField]
        [FormerlySerializedAs("rank")]
        TextMeshProUGUI _rank;

#endif
        public void SetScore(ISongDetail songDetail, ChartLevel level)
        {
            var score = ScoreManager.GetScore(songDetail, level);
#if GODOT
            _panel.Visible = score.PlayCount > 0;
#endif
            if (score.PlayCount == 0)
            {
                _APbg.SetActive(false);
                _archieveRate.enabled = false;
                _rank.text = "";
            }
            else
            {
#if GODOT
                var isClassic = MajEnv.UserSettings.Judge.Mode == JudgeModeOption.Classic;
#else
                var isClassic = MajInstances.GameManager.UserSettings.Judge.Mode == JudgeModeOption.Classic;
#endif
                _archieveRate.text = isClassic ? $"{score.Acc.Classic:F2}%" : $"{score.Acc.DX:F4}%";
                _archieveRate.enabled = true;
                var clear = FormatClearMark(score.ComboState);
                _APbg.SetActive(clear.Length > 0);
                _clearMark.text = clear;
                _rank.text = FormatRank(score.Acc.DX);
            }
        }

        /// <summary>Gets the label used for a saved or newly completed combo.</summary>
        /// <param name="state">The combo awarded by ObjectCounter.</param>
        /// <returns>The source short name, or an empty string when no mark was earned.</returns>
        internal static string FormatClearMark(ComboState state)
        {
            return state switch
            {
                ComboState.APPlus => "AP+",
                ComboState.AP => "AP",
                ComboState.FCPlus => "FC+",
                ComboState.FC => "FC",
                _ => string.Empty
            };
        }

        /// <summary>Uses the original DX rank thresholds on both List and Result.</summary>
        /// <param name="dxacc">DX accuracy in percentage points.</param>
        /// <returns>The rank label, or an empty string below S.</returns>
        internal static string FormatRank(double dxacc)
        {
            return dxacc switch
            {
                >= 100.5f => "SSS+",
                >= 100f => "SSS",
                >= 99.5f => "SS+",
                >= 99f => "SS",
                >= 98f => "S+",
                >= 97f => "S",
                _ => string.Empty
            };
        }
    }
}
