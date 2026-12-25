#if GODOT
#nullable enable
using Godot;
using MajdataPlay.GodotPlayer;
using System;

namespace MajdataPlay.Scenes.Result.Components
{
    /// <summary>Applies the source score animation to the two exported Godot controls.</summary>
    internal sealed class DXScoreDisplayer
    {
        /// <summary>Original score label with converted TextMeshPro formatting.</summary>
        private readonly SceneText _dxScoreDisplayer;

        /// <summary>Filled part of the original score slider.</summary>
        private readonly Control _dxScoreSlider;

        /// <summary>Parallel motion bound to the lifetime of the original score panel.</summary>
        private readonly Tween _motion;

        /// <summary>Connects the converted DX score panel to the source formatter.</summary>
        /// <param name="panel">The DXScoreDisplayer node of the Unity result scene.</param>
        internal DXScoreDisplayer(Control panel)
        {
            _dxScoreDisplayer = new SceneText(panel.GetNode<Label>("DxScore"));
            _dxScoreSlider = panel.GetNode<Control>("SlideBar/Fill");
            _motion = panel.CreateTween().SetParallel().SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Quart);
        }

        /// <summary>Tweens the filled fraction to the value computed by the source controller.</summary>
        /// <param name="targetPercent">Final normalized DX score.</param>
        /// <param name="animationDuration">Original achievement animation duration in seconds.</param>
        private void PlaySliderAnimation(float targetPercent, float animationDuration)
        {
            var value = float.IsFinite(targetPercent) ? targetPercent : 0f;
            _motion.TweenProperty(_dxScoreSlider, "anchor_right", value, animationDuration).From(0f);
        }

        /// <summary>Replaces the LitMotion binding on the score text with a Godot tween.</summary>
        /// <param name="targetScore">Final score.</param>
        /// <param name="totalScore">Perfect score of the played chart.</param>
        /// <param name="rank">Star rank selected by the original score controller.</param>
        /// <param name="animationDuration">Roll duration in seconds.</param>
        private void PlayScoreTextAnimation(long targetScore, long totalScore, int rank, float animationDuration)
        {
            _dxScoreDisplayer.SetFormatted(FormatScore(0, totalScore, rank));
            _motion.TweenMethod(Callable.From<double>(value =>
            {
                _dxScoreDisplayer.SetFormatted(FormatScore((long)Math.Floor(value), totalScore, rank));
            }), 0d, (double)targetScore, animationDuration);
        }
#else
using LitMotion;
using System;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

namespace MajdataPlay.Scenes.Result.Components
{
    public class DXScoreDisplayer : MonoBehaviour
    {
        [SerializeField]
        [FormerlySerializedAs("dxScoreSlider")]
        Slider _dxScoreSlider;

        [SerializeField]
        [FormerlySerializedAs("dxScoreDisplayer")]
        TextMeshProUGUI _dxScoreDisplayer;

        MotionHandle _slideBarAnim;
        MotionHandle _scoreTextAnim;
#if UNITY_EDITOR
        bool _hasTargetPercent;
        float _targetPercent;
        float _valueBeforePreview;
        long _targetDXScore;
        long _totalDXScore;
        int _dxScoreRank;
        string _textBeforePreview = string.Empty;
#endif

#endif
        /// <summary>Starts both original score animations with the chart's final rank.</summary>
        /// <param name="result">The score captured by the final note counter.</param>
        /// <param name="animationDuration">Duration of the result roll in seconds.</param>
        public void SetScore(GameResult result, float animationDuration)
        {
            var score = new DXScoreRank(result.DXScore, result.TotalDXScore);
            var percent = result.DXScore / (float)result.TotalDXScore;
#if UNITY_EDITOR
            _hasTargetPercent = true;
            _targetPercent = percent;
            _targetDXScore = result.DXScore;
            _totalDXScore = result.TotalDXScore;
            _dxScoreRank = score.Rank;
#endif
            PlaySliderAnimation(percent, animationDuration);
            PlayScoreTextAnimation(result.DXScore, result.TotalDXScore, score.Rank, animationDuration);
        }

#if !GODOT
#if UNITY_EDITOR
        public void PlayAnimationPreview(float animationDuration)
        {
            _valueBeforePreview = _dxScoreSlider.value;
            _textBeforePreview = _dxScoreDisplayer.text;
            var previewTarget = _hasTargetPercent ? _targetPercent : _dxScoreSlider.maxValue;
            PlaySliderAnimation(previewTarget, animationDuration);
            if (_hasTargetPercent)
            {
                PlayScoreTextAnimation(_targetDXScore, _totalDXScore, _dxScoreRank, animationDuration);
            }
            else if (TryParseDisplayedScore(out var targetScore, out var totalScore, out var rank))
            {
                PlayScoreTextAnimation(targetScore, totalScore, rank, animationDuration);
            }
        }

        public void StopAnimationPreview()
        {
            _slideBarAnim.TryCancel();
            _scoreTextAnim.TryCancel();
            _dxScoreSlider.value = _hasTargetPercent ? _targetPercent : _valueBeforePreview;
            _dxScoreDisplayer.text = _hasTargetPercent
                ? FormatScore(_targetDXScore, _totalDXScore, _dxScoreRank)
                : _textBeforePreview;
        }
#endif

        void PlaySliderAnimation(float targetPercent, float animationDuration)
        {
            _slideBarAnim.TryCancel();
            _slideBarAnim = LMotion.Create(0f, targetPercent, animationDuration)
                                   .WithEase(Ease.OutQuart)
                                   .Bind(value => _dxScoreSlider.value = value);
        }

        void PlayScoreTextAnimation(long targetScore, long totalScore, int rank, float animationDuration)
        {
            _scoreTextAnim.TryCancel();
            _dxScoreDisplayer.text = FormatScore(0, totalScore, rank);
            _scoreTextAnim = LMotion.Create(0d, targetScore, animationDuration)
                                    .WithEase(Ease.OutQuart)
                                    .Bind(value =>
                                    {
                                        var displayedScore = (long)Math.Floor(value);
                                        _dxScoreDisplayer.text = FormatScore(displayedScore, totalScore, rank);
                                    });
        }

#if UNITY_EDITOR
        bool TryParseDisplayedScore(out long score, out long totalScore, out int rank)
        {
            score = 0;
            totalScore = 0;
            rank = 0;
            var text = _dxScoreDisplayer.GetParsedText();
            var slashIndex = text.LastIndexOf('/');
            if (slashIndex <= 0
             || !TryParseNumberBefore(text, slashIndex, out score)
             || !TryParseNumberAfter(text, slashIndex + 1, out totalScore))
            {
                return false;
            }

            var rankSymbolIndex = text.IndexOf('✧');
            if (rankSymbolIndex >= 0)
            {
                TryParseNumberAfter(text, rankSymbolIndex + 1, out rank);
            }
            return true;
        }

        static bool TryParseNumberBefore(string text, int endIndex, out long value)
        {
            var startIndex = endIndex;
            while (startIndex > 0 && char.IsDigit(text[startIndex - 1]))
            {
                startIndex--;
            }
            return long.TryParse(text.Substring(startIndex, endIndex - startIndex), out value);
        }

        static bool TryParseNumberAfter(string text, int startIndex, out long value)
        {
            var endIndex = startIndex;
            while (endIndex < text.Length && char.IsDigit(text[endIndex]))
            {
                endIndex++;
            }
            return long.TryParse(text.Substring(startIndex, endIndex - startIndex), out value);
        }

        static bool TryParseNumberAfter(string text, int startIndex, out int value)
        {
            var endIndex = startIndex;
            while (endIndex < text.Length && char.IsDigit(text[endIndex]))
            {
                endIndex++;
            }
            return int.TryParse(text.Substring(startIndex, endIndex - startIndex), out value);
        }
#endif

#endif
        /// <summary>Formats the DX score text used by the roll animation.</summary>
        /// <param name="score">Current displayed score.</param>
        /// <param name="totalScore">Maximum possible score.</param>
        /// <param name="rank">DX stars of the final score.</param>
        /// <returns>The formatted score and rank.</returns>
        internal static string FormatScore(long score, long totalScore, int rank)
        {
            return rank > 0
                ? $"<Color=#A2C830>✧{rank}<Color=#4C3A37> {score}/{totalScore}"
                : $"<Color=#4C3A37> {score}/{totalScore}";
        }

#if !GODOT
        void OnDestroy()
        {
            _slideBarAnim.TryCancel();
            _scoreTextAnim.TryCancel();
        }
#endif
    }
}
