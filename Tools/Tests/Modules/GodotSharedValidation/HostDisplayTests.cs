#nullable enable
using Godot;
using MajdataPlay.Tests;
using NUnit.Framework;
using System.Diagnostics;

namespace MajdataPlay.Tests.GodotValidation
{
    /// <summary>Checks the desktop settings that the source GameManager applies at startup.</summary>
    public class HostDisplayTests
    {
        /// <summary>The field holding the resolution chosen at startup.</summary>
        private const string ResolutionField = "s_fullscreenResolution";

        /// <summary>The fullscreen resolution of the running host.</summary>
        private Vector2I? _savedResolution;

        /// <summary>Saves the resolution of the host.</summary>
        [SetUp]
        public void SetUp()
        {
            _savedResolution = PrivateMember.GetStaticField<Vector2I?>(typeof(GameManager), ResolutionField);
        }

        /// <summary>Restores the resolution of the host.</summary>
        [TearDown]
        public void TearDown()
        {
            PrivateMember.SetStaticField(typeof(GameManager), ResolutionField, _savedResolution);
        }

        /// <summary>Checks the priority classes of EnterTitle, EnterTestMode and EnterView.</summary>
        [Test]
        public void ProcessPriority_FollowsTheMode()
        {
            Assert.That(GameManager.GetProcessPriority(RunningMode.Play), Is.EqualTo(ProcessPriorityClass.AboveNormal));
            Assert.That(GameManager.GetProcessPriority(RunningMode.Test), Is.EqualTo(ProcessPriorityClass.AboveNormal));
            Assert.That(GameManager.GetProcessPriority(RunningMode.View), Is.EqualTo(ProcessPriorityClass.BelowNormal));
        }

        /// <summary>Checks the values the source accepts and ignores.</summary>
        /// <param name="value">The setting.</param>
        /// <param name="width">The expected width, or zero when the setting is ignored.</param>
        /// <param name="height">The expected height, or zero when the setting is ignored.</param>
        [TestCase("1080x1920", 1080, 1920)]
        [TestCase("720X1280", 720, 1280)]
        [TestCase("Auto", 0, 0)]
        [TestCase("", 0, 0)]
        [TestCase(null, 0, 0)]
        [TestCase("1080x", 0, 0)]
        [TestCase("0x1920", 0, 0)]
        public void ParseResolution_AcceptsWidthAndHeight(string? value, int width, int height)
        {
            var expected = width == 0 ? (Vector2I?)null : new Vector2I(width, height);

            Assert.That(GameManager.ParseResolution(value), Is.EqualTo(expected));
        }

        /// <summary>Checks that only a resolution with the shape of the display replaces its size.</summary>
        /// <param name="displayWidth">The display width.</param>
        /// <param name="displayHeight">The display height.</param>
        /// <param name="width">The configured width.</param>
        /// <param name="height">The configured height.</param>
        /// <param name="isApplied">Whether the resolution keeps the layout.</param>
        [TestCase(2160, 3840, 1080, 1920, true)]
        [TestCase(1080, 1920, 720, 1280, true)]
        [TestCase(1366, 768, 683, 384, true)]
        [TestCase(1920, 1080, 1080, 1920, false)]
        [TestCase(1200, 1920, 1080, 1920, false)]
        public void SelectOutputSize_KeepsTheLayout(int displayWidth, int displayHeight, int width, int height, bool isApplied)
        {
            var display = new Vector2I(displayWidth, displayHeight);
            var resolution = new Vector2I(width, height);

            Assert.That(GameManager.SelectOutputSize(display, resolution), Is.EqualTo(isApplied ? resolution : display));
        }

        /// <summary>Checks that the resolution becomes the render size of a fullscreen window and is ignored in a window.</summary>
        [Test]
        public void ApplyRenderTarget_RendersFullscreenAtTheResolution()
        {
            var reference = new Vector2I(1080, 1920);
            var resolution = new Vector2I(540, 960);
            PrivateMember.SetStaticField(typeof(GameManager), ResolutionField, resolution);
            using var window = new Window { Size = reference, Mode = Window.ModeEnum.Fullscreen };
            var parameters = MajEnv.SystemSettings.Rendering.GetEffectiveParameters();
            var expected = (Vector2I)((Vector2)resolution * (parameters.RenderScale / 100f));

            GameManager.ApplyRenderTarget(window, reference, false);

            Assert.That(window.ContentScaleMode, Is.EqualTo(Window.ContentScaleModeEnum.Viewport));
            Assert.That(window.ContentScaleSize, Is.EqualTo(expected));

            window.Mode = Window.ModeEnum.Windowed;
            Assert.That(GameManager.GetOutputSize(window), Is.EqualTo(window.Size));
        }
    }
}
