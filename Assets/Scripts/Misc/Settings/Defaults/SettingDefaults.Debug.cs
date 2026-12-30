using MajdataPlay.Diagnostics;
#nullable enable
namespace MajdataPlay.Settings
{
    public static partial class SettingDefaults
    {
        public static class Debug
        {
            public const float DisplayOffset = 0f;

            /// <summary>Gets the default for the frame-driven answer sound fallback.</summary>
            public const bool LegacyAnswerSound = false;

            public const int MaxQueuedFrames = 2;

            public const bool FrameTimingDiagnostics = false;

            /// <summary>Gets the default for judging a press at the time it happened instead of the frame time.</summary>
            public const bool InputTimestampJudge = true;

#if UNITY_ANDROID || UNITY_IOS || UNITY_OPENHARMONY
            public const int TapPoolCapacity = 48;

            public const int HoldPoolCapacity = 48;
#else
            public const int TapPoolCapacity = 96;

            public const int HoldPoolCapacity = 96;
#endif

            public const int TouchPoolCapacity = 64;

            public const int TouchHoldPoolCapacity = 64;

#if UNITY_ANDROID || UNITY_IOS || UNITY_OPENHARMONY
            public const int EachLinePoolCapacity = 24;
#else
            public const int EachLinePoolCapacity = 48;
#endif

            public const LogLevel DebugLevel = LogLevel.Info;
        }
    }
}
