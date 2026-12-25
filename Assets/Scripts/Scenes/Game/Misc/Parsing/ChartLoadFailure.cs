#nullable enable
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Recording;
using MajSimai;
using System;

namespace MajdataPlay.Scenes.Game
{
    /// <summary>Describes a chart preparation error to the player in both engine hosts.</summary>
    internal readonly struct ChartLoadFailure
    {
        /// <summary>Gets the localized text shown on the loading canvas.</summary>
        internal string Message { get; }

        /// <summary>Gets whether the round returns to the song list instead of leaving the message on screen.</summary>
        internal bool ReturnsToList { get; }

        /// <summary>Gets whether no specific message exists for the error.</summary>
        internal bool IsUnknown { get; }

        /// <summary>Classifies an error thrown while loading a round.</summary>
        /// <param name="error">The original exception, other than a cancellation.</param>
        internal ChartLoadFailure(Exception error)
        {
            ReturnsToList = false;
            IsUnknown = false;
            switch (error)
            {
                case EmptyChartException:
                    Message = "MAJTEXT_ERR_EMPTY_CHART".i18n();
                    ReturnsToList = true;
                    break;
                case OBSRecorderException:
                    Message = "MAJTEXT_ERR_OBSERROR".i18n();
                    ReturnsToList = true;
                    break;
                case InvalidSimaiMarkupException syntaxE:
                    Message = $"{"MAJTEXT_ERR_INVALID_SYNTAX".i18n()}\n(at L{syntaxE.Line}:C{syntaxE.Column}) \"{syntaxE.Content}\"\n{syntaxE.Message}";
                    break;
                case HttpException:
                    Message = "MAJTEXT_ERR_DOWNLOAD_FAILED".i18n();
                    break;
                case InvalidAudioTrackException audioEx:
                    Message = $"{"MAJTEXT_ERR_LOAD_CHART_FAILED".i18n()}\n{audioEx.Message}";
                    break;
                default:
                    Message = $"{"MAJTEXT_ERR_UNKNOWN".i18n()}\n{error.Message}";
                    IsUnknown = true;
                    break;
            }
        }
    }
}
