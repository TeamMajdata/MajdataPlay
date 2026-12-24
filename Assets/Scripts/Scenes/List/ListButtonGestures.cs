using MajdataPlay.IO;

#nullable enable
namespace MajdataPlay.Scenes.List
{
    /// <summary>Resolves competing list holds, releases and repeats without playing audio or navigating.</summary>
    internal struct ListButtonGestures
    {
        /// <summary>Duration beyond which releasing start requests practice.</summary>
        private const float PracticeThreshold = 1f;

        /// <summary>Duration beyond which continuing to hold start requests practice.</summary>
        private const float AutomaticPracticeThreshold = 1.6f;

        /// <summary>Auto-repeat state for the two selection directions.</summary>
        private InputRepeatState _selection;

        /// <summary>Time spent holding start on a playable song.</summary>
        private UiHoldState _practice;

        /// <summary>Time spent holding the logout button.</summary>
        private UiHoldState _logout;

        /// <summary>Time spent holding the search button for a refresh.</summary>
        private UiHoldState _refresh;

        /// <summary>Whether the current practice hold already played its sound.</summary>
        private bool _playedCue;

        /// <summary>Prevents a direction held during initialization from immediately moving the selection.</summary>
        internal void SuppressSelectionUntilRelease()
        {
            _selection.SuppressUntilRelease();
        }

        /// <summary>Evaluates one frame. Completed releases take precedence over repeats and held shortcuts.</summary>
        /// <param name="context">The current input dispatch.</param>
        /// <param name="actions">Physical bindings for this list.</param>
        /// <param name="elapsed">Menu time step in seconds.</param>
        /// <param name="hasSong">Whether a practice target exists.</param>
        /// <param name="online">Whether logout is available.</param>
        /// <returns>At most one command to apply to the current selection.</returns>
        internal ListButtonCommand Update(ref UiInputContext context, ListInputActions actions,
            float elapsed, bool hasSong, bool online)
        {
            var start = context.Read(actions.Start);
            var searchOrRefresh = context.Read(actions.SearchOrRefresh);
            var next = context.TryConsume(actions.NextSong, UiTrigger.Held);
            var previous = context.TryConsume(actions.PreviousSong, UiTrigger.Held);
            var logout = context.TryConsume(actions.Logout, UiTrigger.Held);
            // Sample delayed actions on every frame, including frames won by another command.
            var search = context.TryConsume(actions.Search, UiTrigger.ClickCompleted);
            var settings = context.TryConsume(actions.Settings, UiTrigger.ClickCompleted);

            _logout.Advance(logout, elapsed);
            _refresh.Advance(searchOrRefresh.IsPressed, elapsed);
            if (!start.IsPressed || !hasSong)
            {
                _practice.Cancel();
                _playedCue = false;
            }
            if (context.TryConsume(actions.Start, UiTrigger.ReleaseCompleted))
            {
                return hasSong && start.ReleaseHeldDuration > PracticeThreshold
                    ? ListButtonCommand.Practice
                    : ListButtonCommand.Start;
            }
            if (context.TryConsume(actions.SearchOrRefresh, UiTrigger.ReleaseCompleted))
            {
                return ListButtonCommand.Search;
            }
            if (_selection.Update(next, previous, elapsed, 0.4f, 0.15f, out var direction))
            {
                return direction > 0 ? ListButtonCommand.NextSong : ListButtonCommand.PreviousSong;
            }
            if (next || previous)
            {
                return ListButtonCommand.None;
            }
            if (hasSong && start.IsPressed)
            {
                var cue = !_playedCue && _practice.IsGreaterThan(PracticeThreshold);
                var automatic = _practice.IsGreaterThan(AutomaticPracticeThreshold);
                _practice.Advance(true, elapsed);
                if (cue)
                {
                    _playedCue = true;
                    return ListButtonCommand.PracticeCue;
                }
                return automatic ? ListButtonCommand.Practice : ListButtonCommand.None;
            }
            if (logout)
            {
                return online && _logout.IsAtLeast(1f) ? ListButtonCommand.Logout : ListButtonCommand.None;
            }
            if (searchOrRefresh.IsPressed)
            {
                return _refresh.IsAtLeast(3f) ? ListButtonCommand.Refresh : ListButtonCommand.None;
            }
            if (search)
            {
                return ListButtonCommand.Search;
            }
            if (settings)
            {
                return ListButtonCommand.Settings;
            }
            if (context.TryConsume(actions.PreviousDifficulty, UiTrigger.Pressed))
            {
                return ListButtonCommand.PreviousDifficulty;
            }
            var nextDifficulty = context.TryConsume(actions.NextDifficulty, UiTrigger.Pressed);
            return nextDifficulty ? ListButtonCommand.NextDifficulty : ListButtonCommand.None;
        }
    }
}
