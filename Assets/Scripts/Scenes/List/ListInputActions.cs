using MajdataPlay.IO;

#nullable enable
namespace MajdataPlay.Scenes.List
{
    /// <summary>Physical layout of the song selection screen.</summary>
    internal sealed class ListInputActions : UiActionMap
    {
        /// <summary>Declares all controls once, including the gesture recognizer's sensor layout.</summary>
        internal ListInputActions()
        {
            PreviousCollection = Bind(SensorArea.B8);
            NextCollection = Bind(SensorArea.B1);
            TouchMascot = Bind(SensorArea.D5, SensorArea.E5);
            Favorite = BindRaw(SensorArea.B2);
            Random = BindRaw(SensorArea.C);
            Swipe = Register(UiActionBinding.AllSensors(UiActionSampling.RawState, UiActionAggregation.PerSource));
            NextDifficulty = Bind(ButtonZone.A1);
            PreviousDifficulty = Bind(ButtonZone.A8);
            NextSong = Bind(ButtonZone.A3);
            PreviousSong = Bind(ButtonZone.A6);
            Start = Bind(ButtonZone.A4);
            Logout = Bind(ButtonZone.A5);
            SearchOrRefresh = Bind(ButtonZone.P1);
            Search = Bind(ButtonZone.A2);
            Settings = Bind(ButtonZone.A7);
        }

        /// <summary>Select the previous collection.</summary>
        internal UiActionBinding PreviousCollection { get; }

        /// <summary>Select the next collection.</summary>
        internal UiActionBinding NextCollection { get; }

        /// <summary>Play the mascot touch reaction.</summary>
        internal UiActionBinding TouchMascot { get; }

        /// <summary>Arm the favorite hold unless a swipe claims it.</summary>
        internal UiActionBinding Favorite { get; }

        /// <summary>Hold the center for a random selection.</summary>
        internal UiActionBinding Random { get; }

        /// <summary>All raw touch edges in sensor order for the swipe recognizer.</summary>
        internal UiActionBinding Swipe { get; }

        /// <summary>Increase chart difficulty.</summary>
        internal UiActionBinding NextDifficulty { get; }

        /// <summary>Decrease chart difficulty.</summary>
        internal UiActionBinding PreviousDifficulty { get; }

        /// <summary>Move forward, repeating while held.</summary>
        internal UiActionBinding NextSong { get; }

        /// <summary>Move backward, repeating while held.</summary>
        internal UiActionBinding PreviousSong { get; }

        /// <summary>Enter a chart or hold for practice.</summary>
        internal UiActionBinding Start { get; }

        /// <summary>Hold to sign out when online.</summary>
        internal UiActionBinding Logout { get; }

        /// <summary>Release to search or hold to refresh.</summary>
        internal UiActionBinding SearchOrRefresh { get; }

        /// <summary>Open search after the confirmation window.</summary>
        internal UiActionBinding Search { get; }

        /// <summary>Open settings after the confirmation window.</summary>
        internal UiActionBinding Settings { get; }
    }
}
