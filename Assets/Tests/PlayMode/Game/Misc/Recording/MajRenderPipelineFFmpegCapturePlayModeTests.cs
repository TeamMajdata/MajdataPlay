using System;
using System.Collections;
using System.Diagnostics;
using System.Threading;
using FFmpeg.AutoGen;
using MajdataPlay.FFmpeg;
using MajdataPlay.FFmpeg.Internal;
using MajdataPlay.Recording;
using MajdataPlay.Rendering;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Recording.PlayMode
{
    /// <summary>
    /// Verifies that the FFmpeg plugin records a main-display camera rendered by MRP through the services the game installs at
    /// startup: <see cref="MajRenderPipelineFFmpegCaptureBridge"/> and <see cref="FileSystemFFmpegOutputFileOpener"/>.
    /// </summary>
    /// <remarks>Moved from the plugin's own Play Mode tests, which no longer rely on the game's adapters.</remarks>
    public class MajRenderPipelineFFmpegCapturePlayModeTests
    {
        /// <summary>Owns the output files of the current test.</summary>
        private TemporaryDirectory _directory = null!;
        /// <summary>Tracks the objects created by the current test.</summary>
        private TestObjects _objects = null!;

        /// <summary>Skips the test without MRP or the native FFmpeg libraries and creates the output directory and object tracker.</summary>
        [SetUp]
        public void SetUp()
        {
            if (!(GraphicsSettings.currentRenderPipeline is MajRenderPipelineAsset))
            {
                Assert.Ignore("The project does not use the Maj Render Pipeline.");
            }

            RequireNativeLibraries();
            _directory = new TemporaryDirectory();
            _objects = new TestObjects();
        }

        /// <summary>Destroys created objects and output files.</summary>
        [TearDown]
        public void TearDown()
        {
            _objects?.Dispose();
            DisposeWhenReleased(_directory);
        }

        /// <summary>Checks the resolved color and callback lifetime on a manually rendered main display camera.</summary>
        [Test]
        public void TextureCapture_MainDisplay_ProvidesResolvedColorUntilRemoved()
        {
            var camera = _objects.Add<Camera>("Surface recording camera");
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            var calls = 0;
            var resolved = false;
            Action<RenderTexture, CommandBuffer> capture = (color, commands) =>
            {
                calls++;
                resolved = commands != null && color != null && color.IsCreated() && color.antiAliasing == 1
                    && color.width > 0 && color.height > 0;
            };

            MajCameraCaptureBridge.AddTextureCaptureAction(camera, capture);
            try
            {
                camera.Render();
                Assert.That(calls, Is.EqualTo(1));
                Assert.That(resolved, Is.True);
            }
            finally
            {
                MajCameraCaptureBridge.RemoveTextureCaptureAction(camera, capture);
            }

            camera.Render();
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(MajCameraCaptureBridge.GetTextureCaptureActions(camera), Is.Empty);
        }

        /// <summary>Checks that recording a main-display camera registers with the MRP capture bridge only while recording.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Record_MainDisplay_UsesMajCaptureBridge()
        {
            Assert.That(FFmpegOutputFiles.Opener, Is.SameAs(FileSystemFFmpegOutputFileOpener.Instance));
            var camera = _objects.Add<Camera>("Recorded camera");
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.2f, 0.7f, 0.4f, 1f);
            camera.enabled = false;
            var capturer = camera.gameObject.AddComponent<FFmpegCameraCapturer>();
            capturer.Options = new EncoderOptions
            {
                Width = 64,
                Height = 48,
                FrameRate = 30,
                Format = VideoEncodingFormat.MPEG4,
                MaximumSoftwareThreads = 1,
                BitRate = 200000,
                MaximumBitRate = 400000,
                RateControlMode = VideoRateControlMode.CBR
            };
            capturer.ReadbackOrientation = CameraReadbackOrientation.TopFirst;
            var path = System.IO.Path.Combine(_directory.Location, "display.mkv");
            var start = capturer.StartRecordingAsync(path);
            yield return Until(() => start.IsCompleted);

            Assert.That(MajCameraCaptureBridge.GetCaptureActions(camera).Length, Is.EqualTo(1));
            yield return RenderFor(camera, 0.4);

            capturer.PauseRecording();
            Assert.That(capturer.State, Is.EqualTo(CameraCaptureState.Paused));
            Assert.That(capturer.IsPaused, Is.True);
            Assert.That(MajCameraCaptureBridge.GetCaptureActions(camera).Length, Is.EqualTo(0));
            var pausedTime = capturer.TimeSeconds;
            yield return RenderFor(camera, 0.1);
            Assert.That(capturer.TimeSeconds, Is.EqualTo(pausedTime));

            capturer.ResumeRecording();
            Assert.That(capturer.State, Is.EqualTo(CameraCaptureState.Recording));
            Assert.That(MajCameraCaptureBridge.GetCaptureActions(camera).Length, Is.EqualTo(1));
            yield return RenderFor(camera, 0.2);

            var stop = capturer.StopRecordingAsync();
            yield return Until(() => stop.IsCompleted);

            Assert.That(stop.Status, Is.EqualTo(System.Threading.Tasks.TaskStatus.RanToCompletion));
            Assert.That(MajCameraCaptureBridge.GetCaptureActions(camera).Length, Is.EqualTo(0));
            Assert.That(capturer.EncodedFrames, Is.GreaterThan(2));
            Assert.That(CountFrames(path), Is.EqualTo(capturer.EncodedFrames));
        }

        /// <summary>Ignores the calling test when the native FFmpeg libraries cannot be loaded in this Editor.</summary>
        private static void RequireNativeLibraries()
        {
            try
            {
                if (ffmpeg.avutil_version() >> 16 != ffmpeg.LibraryVersionMap["avutil"])
                {
                    Assert.Ignore("The loaded FFmpeg libraries do not match the pinned ABI.");
                }
            }
            catch (DllNotFoundException error)
            {
                Assert.Ignore("Native FFmpeg libraries are unavailable: " + error.Message);
            }
            catch (EntryPointNotFoundException error)
            {
                Assert.Ignore("Native FFmpeg libraries are incomplete: " + error.Message);
            }
        }

        /// <summary>Deletes a temporary directory, retrying briefly while the encoder worker that outlives its session still holds the file.</summary>
        /// <param name="directory">The directory to delete, or null when the test was skipped before creating one.</param>
        /// <exception cref="System.IO.IOException">A file is still in use after the retry window.</exception>
        private static void DisposeWhenReleased(TemporaryDirectory? directory)
        {
            if (directory == null)
            {
                return;
            }

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (true)
            {
                try
                {
                    directory.Dispose();
                    return;
                }
                catch (System.IO.IOException) when (DateTime.UtcNow < deadline)
                {
                    Thread.Sleep(20);
                }
            }
        }

        /// <summary>Yields frames until a condition holds or ten seconds elapse; the caller asserts the outcome.</summary>
        /// <param name="condition">The condition to wait for.</param>
        /// <returns>The waiting coroutine.</returns>
        private static IEnumerator Until(Func<bool> condition)
        {
            var watch = Stopwatch.StartNew();
            while (!condition() && watch.Elapsed.TotalSeconds < 10)
            {
                yield return null;
            }
        }

        /// <summary>Renders the camera once per frame for the requested wall-clock time.</summary>
        /// <param name="camera">The recorded camera.</param>
        /// <param name="seconds">The recording time.</param>
        /// <returns>The rendering coroutine.</returns>
        private static IEnumerator RenderFor(Camera camera, double seconds)
        {
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed.TotalSeconds < seconds)
            {
                if (camera != null)
                {
                    camera.Render();
                }

                yield return null;
            }
        }

        /// <summary>Decodes a recording and returns its frame count.</summary>
        /// <param name="path">The recorded file.</param>
        /// <returns>The number of decoded frames.</returns>
        private static int CountFrames(string path)
        {
            using var decoder = new FFmpegVideoDecoder();
            decoder.Open(path, CancellationToken.None);
            var count = 0;
            while (true)
            {
                using var frame = decoder.ReadFrame();
                if (frame == null)
                {
                    return count;
                }

                count++;
            }
        }
    }
}
