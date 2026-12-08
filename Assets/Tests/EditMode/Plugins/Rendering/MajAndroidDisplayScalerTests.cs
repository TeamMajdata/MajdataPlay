#nullable enable
using System;
using System.Collections.Generic;
using MajdataPlay.Rendering;
using NUnit.Framework;

namespace MajdataPlay.Tests.Plugins.Rendering
{
    /// <summary>
    /// Verifies <see cref="MajAndroidDisplayScaler"/>: identical requests to the stock Android display scaling while no
    /// external owner is active, and phone-baseline protection around an external display owner.
    /// </summary>
    public class MajAndroidDisplayScalerTests
    {
        /// <summary>The native phone buffer width of the substitute display.</summary>
        private const int PhoneWidth = 1080;
        /// <summary>The native phone buffer height of the substitute display.</summary>
        private const int PhoneHeight = 2400;

        /// <summary>
        /// Checks that, without an external override, randomized sequences of configuration, restore, refresh, tick,
        /// orientation and surface changes produce exactly the requests and statuses of the stock implementation.
        /// </summary>
        /// <param name="seed">The random sequence seed.</param>
        [TestCase(1)]
        [TestCase(7)]
        [TestCase(42)]
        [TestCase(2024)]
        [TestCase(65535)]
        public void WithoutExternalOverride_MatchesStockRequestTrace(int seed)
        {
            var random = new Random(seed);
            var stockDisplay = new FakeDisplayBuffer(PhoneWidth, PhoneHeight);
            var scalerDisplay = new FakeDisplayBuffer(PhoneWidth, PhoneHeight);
            var stock = new StockDisplayScaler(stockDisplay);
            var scaler = new MajAndroidDisplayScaler(scalerDisplay);
            var percents = new[] { 10, 50, 75, 80, 99, 100, 120, 0 };

            for (var step = 0; step < 400; step++)
            {
                var operation = random.Next(8);
                switch (operation)
                {
                    case 0:
                    case 1:
                        {
                            var percent = percents[random.Next(percents.Length)];
                            stock.Configure(percent);
                            scaler.Configure(percent);
                            break;
                        }
                    case 2:
                        stock.Restore();
                        scaler.Restore();
                        break;
                    case 3:
                        stock.RequestRefresh();
                        scaler.RequestRefresh();
                        break;
                    case 4:
                    case 5:
                        stock.Tick();
                        scaler.Tick();
                        break;
                    case 6:
                        {
                            var landscape = random.Next(2) == 0;
                            var width = landscape ? PhoneHeight : PhoneWidth;
                            var height = landscape ? PhoneWidth : PhoneHeight;
                            stockDisplay.SetScreen(width, height);
                            scalerDisplay.SetScreen(width, height);
                            break;
                        }
                    default:
                        {
                            var available = random.Next(4) != 0;
                            var hold = random.Next(3) == 0;
                            stockDisplay.Available = available;
                            scalerDisplay.Available = available;
                            stockDisplay.HoldWrites = hold;
                            scalerDisplay.HoldWrites = hold;
                            break;
                        }
                }
                Assert.That(scalerDisplay.Trace, Is.EqualTo(stockDisplay.Trace), $"request trace differs at step {step}");
                Assert.That(scaler.Status, Is.EqualTo(stock.Status), $"status differs at step {step}");
            }
            Assert.That(stockDisplay.Trace.Count, Is.GreaterThan(0), "the sequence exercised display requests");
        }

        /// <summary>
        /// Checks the sequence 80% → 100% → external on → external off → Tick: the restored phone buffer reports
        /// Disabled instead of staying in Restoring against a zeroed request.
        /// </summary>
        [Test]
        public void RestoredThenExternalRoundTrip_SettlesDisabled()
        {
            var display = new FakeDisplayBuffer(PhoneWidth, PhoneHeight);
            var scaler = new MajAndroidDisplayScaler(display);

            scaler.Configure(80);
            Assert.That(display.RenderingWidth, Is.EqualTo(864));
            Assert.That(display.RenderingHeight, Is.EqualTo(1920));
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Active));
            scaler.Configure(100);
            Assert.That(display.RenderingWidth, Is.EqualTo(PhoneWidth));
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Disabled));

            scaler.SetExternalOverride(true);
            display.SetBuffer(1080, 1920);
            scaler.Tick();
            Assert.That(display.Trace.Count, Is.EqualTo(2), "no write while the external owner holds the buffer");
            display.SetBuffer(PhoneWidth, PhoneHeight);
            scaler.SetExternalOverride(false);
            scaler.Tick();

            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Disabled));
            Assert.That(display.RenderingWidth, Is.EqualTo(PhoneWidth));
            Assert.That(display.RenderingHeight, Is.EqualTo(PhoneHeight));
            scaler.Tick();
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Disabled));
        }

        /// <summary>Checks that a buffer left at the external size by the external owner is restored to the baseline.</summary>
        [Test]
        public void ExternalLeavesCabinetBuffer_RestoresBaseline()
        {
            var display = new FakeDisplayBuffer(PhoneWidth, PhoneHeight);
            var scaler = new MajAndroidDisplayScaler(display);
            scaler.Configure(80);
            scaler.Configure(100);

            scaler.SetExternalOverride(true);
            display.SetBuffer(1080, 1920);
            scaler.SetExternalOverride(false);
            scaler.Tick();

            Assert.That(display.RenderingWidth, Is.EqualTo(PhoneWidth));
            Assert.That(display.RenderingHeight, Is.EqualTo(PhoneHeight));
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Disabled));
        }

        /// <summary>Checks that a retained reduction is reapplied after the external owner releases the buffer.</summary>
        [Test]
        public void ReducedThroughExternal_ReappliesReduction()
        {
            var display = new FakeDisplayBuffer(PhoneWidth, PhoneHeight);
            var scaler = new MajAndroidDisplayScaler(display);
            scaler.Configure(80);

            scaler.SetExternalOverride(true);
            display.SetBuffer(1080, 1920);
            scaler.SetExternalOverride(false);
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Unconfirmed));
            scaler.Tick();

            Assert.That(display.RenderingWidth, Is.EqualTo(864));
            Assert.That(display.RenderingHeight, Is.EqualTo(1920));
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Active));
        }

        /// <summary>Checks that an external buffer present at launch never becomes the phone baseline.</summary>
        [Test]
        public void ConfiguredWhileExternal_CapturesPhoneBaselineLater()
        {
            var display = new FakeDisplayBuffer(1080, 1920);
            var scaler = new MajAndroidDisplayScaler(display);
            scaler.SetExternalOverride(true);
            scaler.Configure(50);
            scaler.Tick();
            Assert.That(display.Trace, Is.Empty);
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Unconfirmed));

            display.SetBuffer(PhoneWidth, PhoneHeight);
            scaler.SetExternalOverride(false);
            scaler.Tick();
            Assert.That(display.RenderingWidth, Is.EqualTo(540));
            Assert.That(display.RenderingHeight, Is.EqualTo(1200));
            scaler.Configure(100);
            Assert.That(display.RenderingWidth, Is.EqualTo(PhoneWidth), "the phone buffer, not 1080x1920, is the baseline");
            Assert.That(display.RenderingHeight, Is.EqualTo(PhoneHeight));
            Assert.That(scaler.Status, Is.EqualTo(MajSystemScalingStatus.Disabled));
        }

        /// <summary>
        /// A verbatim copy of the stock <c>MajAndroidDisplayResolution</c> state machine before the external-owner hook,
        /// running against <see cref="IMajDisplayBuffer"/> so that its request trace can be compared.
        /// </summary>
        private sealed class StockDisplayScaler
        {
            /// <summary>The display buffer to read and resize.</summary>
            private readonly IMajDisplayBuffer _display;
            /// <summary>Retains the selected reduction while restoring the original buffer.</summary>
            private int _reducedPercent = 100;
            /// <summary>Records whether the original display-buffer size has been captured.</summary>
            private bool _hasBaseline;
            /// <summary>Tracks whether display reduction is currently requested.</summary>
            private bool _reduced;
            /// <summary>Forces a request after a setting or foreground-state change.</summary>
            private bool _refreshRequested;
            /// <summary>Stores the buffer width before the first scaling request.</summary>
            private int _baselineWidth;
            /// <summary>Stores the buffer height before the first scaling request.</summary>
            private int _baselineHeight;
            /// <summary>Caches the screen width used to detect orientation or surface changes.</summary>
            private int _screenWidth;
            /// <summary>Caches the screen height used to detect orientation or surface changes.</summary>
            private int _screenHeight;
            /// <summary>Stores the last requested buffer width to avoid repeated API calls.</summary>
            private int _requestedWidth;
            /// <summary>Stores the last requested buffer height to avoid repeated API calls.</summary>
            private int _requestedHeight;

            /// <summary>Creates the stock state machine for a display buffer.</summary>
            /// <param name="display">The display buffer to read and resize.</param>
            public StockDisplayScaler(IMajDisplayBuffer display)
            {
                _display = display;
            }

            /// <summary>Gets scaling status from actual display dimensions.</summary>
            public MajSystemScalingStatus Status
            {
                get
                {
                    if (!_hasBaseline)
                    {
                        return _reduced ? MajSystemScalingStatus.Unconfirmed : MajSystemScalingStatus.Disabled;
                    }
                    var matches = _display.IsAvailable && _display.RenderingWidth == _requestedWidth
                        && _display.RenderingHeight == _requestedHeight;
                    if (_reduced)
                    {
                        return matches && !_refreshRequested
                            ? MajSystemScalingStatus.Active : MajSystemScalingStatus.Unconfirmed;
                    }
                    return matches ? MajSystemScalingStatus.Disabled : MajSystemScalingStatus.Restoring;
                }
            }

            /// <summary>Requests a reduced display buffer, or restores it at 100 percent.</summary>
            /// <param name="percent">The requested native-display percentage.</param>
            public void Configure(int percent)
            {
                percent = Math.Clamp(percent, 10, 100);
                if (percent == 100)
                {
                    Restore();
                    return;
                }
                if (_reduced && _reducedPercent == percent)
                {
                    return;
                }
                _reducedPercent = percent;
                _reduced = true;
                _refreshRequested = true;
                if (!TryCaptureBaseline())
                {
                    return;
                }
                ApplyRequestedSize();
            }

            /// <summary>Restores the buffer dimensions captured before display scaling began.</summary>
            public void Restore()
            {
                if (!_reduced)
                {
                    return;
                }
                _reduced = false;
                if (!_hasBaseline)
                {
                    _refreshRequested = false;
                    return;
                }
                _refreshRequested = true;
                ApplyRequestedSize();
            }

            /// <summary>Schedules reapplication after foregrounding.</summary>
            public void RequestRefresh()
            {
                if (_hasBaseline && _reduced)
                {
                    _refreshRequested = true;
                }
            }

            /// <summary>Applies pending display-size requests.</summary>
            public void Tick()
            {
                if (!_hasBaseline && (!_reduced || !TryCaptureBaseline()))
                {
                    return;
                }
                if (_reduced || _refreshRequested)
                {
                    ApplyRequestedSize();
                }
            }

            /// <summary>Captures the original buffer once.</summary>
            /// <returns>True when valid baseline dimensions are available.</returns>
            private bool TryCaptureBaseline()
            {
                if (_hasBaseline)
                {
                    return true;
                }
                if (!_display.IsAvailable || _display.RenderingWidth <= 0 || _display.RenderingHeight <= 0)
                {
                    return false;
                }
                _baselineWidth = _display.RenderingWidth;
                _baselineHeight = _display.RenderingHeight;
                _hasBaseline = true;
                return true;
            }

            /// <summary>Applies a changed size once without compounding an earlier scaling request.</summary>
            private void ApplyRequestedSize()
            {
                var screenWidth = _display.ScreenWidth;
                var screenHeight = _display.ScreenHeight;
                if (screenWidth <= 0 || screenHeight <= 0)
                {
                    return;
                }
                var refresh = _refreshRequested;
                if (!refresh && _screenWidth == screenWidth && _screenHeight == screenHeight)
                {
                    return;
                }
                if (!_display.IsAvailable)
                {
                    return;
                }
                _refreshRequested = false;
                _screenWidth = screenWidth;
                _screenHeight = screenHeight;
                var nativeWidth = _display.SystemWidth;
                var nativeHeight = _display.SystemHeight;
                var hasNativeSize = nativeWidth > 0 && nativeHeight > 0;
                var width = _reduced && hasNativeSize ? nativeWidth : _baselineWidth;
                var height = _reduced && hasNativeSize ? nativeHeight : _baselineHeight;
                if ((width > height) != (screenWidth > screenHeight))
                {
                    var previousWidth = width;
                    width = height;
                    height = previousWidth;
                }
                var percent = _reduced ? _reducedPercent : 100;
                width = Math.Max(1, width * percent / 100);
                height = Math.Max(1, height * percent / 100);
                var sameRequest = width == _requestedWidth && height == _requestedHeight;
                if (sameRequest && (!refresh || (_display.RenderingWidth == width && _display.RenderingHeight == height)))
                {
                    return;
                }
                _requestedWidth = width;
                _requestedHeight = height;
                _display.SetRenderingResolution(width, height, percent);
            }
        }

        /// <summary>A display substitute that records every rendering-size request.</summary>
        private sealed class FakeDisplayBuffer : IMajDisplayBuffer
        {
            /// <summary>Creates a display with the given initial buffer and the phone's native size.</summary>
            /// <param name="width">The initial screen and rendering width.</param>
            /// <param name="height">The initial screen and rendering height.</param>
            public FakeDisplayBuffer(int width, int height)
            {
                SystemWidth = PhoneWidth;
                SystemHeight = PhoneHeight;
                SetBuffer(width, height);
            }

            /// <summary>Gets the requests in order: width, height and percentage.</summary>
            public List<(int Width, int Height, int Percent)> Trace { get; } = new();
            /// <summary>Gets or sets whether requests are recorded but leave the buffer unchanged.</summary>
            public bool HoldWrites { get; set; }
            /// <summary>Gets or sets whether a display is available.</summary>
            public bool Available { get; set; } = true;
            /// <inheritdoc/>
            public bool IsAvailable => Available;
            /// <inheritdoc/>
            public int ScreenWidth { get; private set; }
            /// <inheritdoc/>
            public int ScreenHeight { get; private set; }
            /// <inheritdoc/>
            public int RenderingWidth { get; private set; }
            /// <inheritdoc/>
            public int RenderingHeight { get; private set; }
            /// <inheritdoc/>
            public int SystemWidth { get; }
            /// <inheritdoc/>
            public int SystemHeight { get; }

            /// <summary>Simulates another owner resizing the buffer.</summary>
            /// <param name="width">The new buffer width.</param>
            /// <param name="height">The new buffer height.</param>
            public void SetBuffer(int width, int height)
            {
                ScreenWidth = width;
                RenderingWidth = width;
                ScreenHeight = height;
                RenderingHeight = height;
            }

            /// <summary>Simulates an orientation or surface change of the screen.</summary>
            /// <param name="width">The new screen width.</param>
            /// <param name="height">The new screen height.</param>
            public void SetScreen(int width, int height)
            {
                ScreenWidth = width;
                ScreenHeight = height;
            }

            /// <inheritdoc/>
            public void SetRenderingResolution(int width, int height, int percent)
            {
                Trace.Add((width, height, percent));
                if (HoldWrites)
                {
                    return;
                }
                RenderingWidth = width;
                RenderingHeight = height;
            }
        }
    }
}
