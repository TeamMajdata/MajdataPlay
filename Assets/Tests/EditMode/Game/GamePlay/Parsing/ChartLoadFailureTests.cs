using System;
using MajdataPlay.IO;
using MajdataPlay.Net;
using MajdataPlay.Recording;
using MajdataPlay.Scenes.Game;
using MajSimai;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.GamePlay.Parsing
{
    /// <summary>Checks how <see cref="ChartLoadFailure"/> reports errors thrown while a round is loading.</summary>
    public class ChartLoadFailureTests
    {
        /// <summary>Checks that only an empty chart and an unavailable recorder leave the round.</summary>
        [Test]
        public void ReturnsToList_IsLimitedToEmptyChartAndRecorder()
        {
            Assert.That(new ChartLoadFailure(new EmptyChartException()).ReturnsToList, Is.True);
            Assert.That(new ChartLoadFailure(new OBSRecorderException()).ReturnsToList, Is.True);
            Assert.That(new ChartLoadFailure(new InvalidAudioTrackException("Broken", "track.mp3")).ReturnsToList, Is.False);
            Assert.That(new ChartLoadFailure(new InvalidOperationException("Other")).ReturnsToList, Is.False);
        }

        /// <summary>Checks that a syntax error names its position, content and cause.</summary>
        [Test]
        public void Message_SyntaxError_ContainsPositionAndContent()
        {
            InvalidSimaiMarkupException? error = null;
            try
            {
                SimaiParser.ParseChart("(120){4}1,(x)2,E");
            }
            catch (InvalidSimaiMarkupException e)
            {
                error = e;
            }
            Assert.That(error, Is.Not.Null);

            var failure = new ChartLoadFailure(error!);

            Assert.That(failure.Message, Does.Contain($"(at L{error!.Line}:C{error.Column}) \"{error.Content}\""));
            Assert.That(failure.Message, Does.EndWith(error.Message));
            Assert.That(failure.IsUnknown, Is.False);
        }

        /// <summary>Checks that the audio and unclassified errors keep the text of the exception.</summary>
        [Test]
        public void Message_OtherErrors_KeepExceptionText()
        {
            var audio = new ChartLoadFailure(new InvalidAudioTrackException("Broken track", "track.mp3"));
            var unknown = new ChartLoadFailure(new InvalidOperationException("Other"));

            Assert.That(audio.Message, Does.EndWith("\nBroken track"));
            Assert.That(audio.IsUnknown, Is.False);
            Assert.That(unknown.Message, Does.EndWith("\nOther"));
            Assert.That(unknown.IsUnknown, Is.True);
        }

        /// <summary>Checks that a failed download is a known error.</summary>
        [Test]
        public void Message_DownloadError_IsKnown()
        {
            var failure = new ChartLoadFailure(new HttpException("https://example.invalid", default, "Offline"));

            Assert.That(failure.IsUnknown, Is.False);
            Assert.That(failure.ReturnsToList, Is.False);
        }
    }
}
