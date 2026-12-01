#nullable enable
using System;
using MajdataPlay.IO.AndroidController;

/// <summary>
/// Regression checks for <see cref="AndroidControllerFrame"/>: the controller frame merge and its aggregation with phone
/// and mouse input. Runs from the standalone FrameMerge harness, so it must not depend on Unity.
/// </summary>
internal static class FrameChecks
{
    /// <summary>The number of checks run so far.</summary>
    private static int s_checks;

    /// <summary>Counts one check and fails when its condition is false.</summary>
    /// <param name="ok">The checked condition.</param>
    /// <exception cref="Exception">The condition is false.</exception>
    private static void Check(bool ok)
    {
        s_checks++;
        if (!ok)
        {
            throw new Exception("Frame merge check " + s_checks);
        }
    }

    /// <summary>Runs every frame merge and aggregation check and prints the count.</summary>
    /// <exception cref="Exception">A check failed.</exception>
    public static void Run()
    {
        s_checks = 0;
        CheckMerge();
        CheckAggregation();
        CheckMixedSources();
        Console.WriteLine("FrameMerge: " + s_checks + " checks passed");
    }

    /// <summary>Checks the controller frame merge.</summary>
    private static void CheckMerge()
    {
        for (var i = 0; i < AndroidControllerFrame.RawTouchCount; i++)
        {
            var touch = new bool[34];
            var buttons = new bool[12];
            var tc = new int[34];
            var bc = new int[8];
            touch[(i + 1) % 34] = true;
            AndroidControllerFrame.Merge(new long[] { 0, 1L << i, 0, 1L << i, 0 }, touch, buttons, tc, bc);
            Check(touch[i]);
            Check(touch[(i + 1) % 34]);
            Check(tc[i] == 1);
            Array.Clear(tc, 0, tc.Length);
            AndroidControllerFrame.Merge(new long[] { 0, 1L << i, 0, 0, 0 }, touch, buttons, tc, bc);
            Check(tc[i] == 0); // held physical touch must not repeat a tap
        }
        for (var i = 0; i < 8; i++)
        {
            var touch = new bool[34];
            var buttons = new bool[12];
            var tc = new int[34];
            var bc = new int[8];
            buttons[(i + 1) % 8] = true;
            bc[i] = 1;
            AndroidControllerFrame.Merge(new long[] { 1L << i, 0, 1L << i, 0, 0 }, touch, buttons, tc, bc);
            Check(buttons[i]);
            Check(buttons[(i + 1) % 8]);
            Check(bc[i] == 1);
            bc[i] = 2;
            AndroidControllerFrame.Merge(new long[] { 1L << i, 0, 1L << i, 0, 0 }, touch, buttons, tc, bc);
            Check(bc[i] == 2);
            Array.Clear(bc, 0, bc.Length);
            AndroidControllerFrame.Merge(new long[] { 1L << i, 0, 0, 0, 0 }, touch, buttons, tc, bc);
            Check(bc[i] == 0);
        }
        foreach (var flags in new long[] { 0, 8 })
        {
            var touch = new bool[34];
            var buttons = new bool[12];
            var tc = new int[34];
            var bc = new int[8];
            var target = flags == 0 ? 9 : 3;
            AndroidControllerFrame.Merge(new long[] { 256, 0, 256, 0, flags }, touch, buttons, tc, bc);
            Check(buttons[target]);
            Check(!buttons[target == 3 ? 9 : 3]);
            Check(bc[3] == (target == 3 ? 1 : 0));
            Array.Clear(bc, 0, bc.Length);
            AndroidControllerFrame.Merge(new long[] { 256, 0, 0, 0, flags }, touch, buttons, tc, bc);
            Check(bc[3] == 0);
            Array.Clear(buttons, 0, buttons.Length);
            AndroidControllerFrame.Merge(new long[] { 0, 0, 0, 0, flags }, touch, buttons, tc, bc);
            Check(!buttons[target]);
        }
        var untouched = new bool[34];
        AndroidControllerFrame.Merge(null, untouched, new bool[12], new int[34], new int[8]);
        AndroidControllerFrame.Merge(new long[4], untouched, new bool[12], new int[34], new int[8]);
        Check(Array.IndexOf(untouched, true) < 0); // malformed frames are ignored
    }

    /// <summary>Checks the pointer-plus-controller aggregation of <see cref="AndroidControllerFrame.ReadPointerFrame"/>.</summary>
    private static void CheckAggregation()
    {
        // A complete between-frame pulse: Java reports the zone held-or-pulsed plus its edge.
        {
            var frame = Aggregate(new long[] { 0, 1L << 5, 0, 1L << 5, 0 }, new bool[35], new int[34]);
            Check(frame.Touch[5]);
            Check(frame.SensorClicks[5] == 1);
        }
        // Two phone taps plus a simultaneous controller edge on the same zone count as two, not three.
        {
            var screenClicks = new int[34];
            screenClicks[2] = 2;
            var frame = Aggregate(new long[] { 0, 1L << 2, 0, 1L << 2, 0 }, new bool[35], screenClicks);
            Check(frame.SensorClicks[2] == 2);
            Check(frame.Touch[2]);
        }
        // A held source keeps the zone on while the other source releases it, without a repeated tap.
        {
            var pointer = new bool[35];
            var frame = Aggregate(new long[] { 0, 1L << 7, 0, 0, 0 }, pointer, new int[34]);
            Check(frame.Touch[7]);
            Check(frame.SensorClicks[7] == 0);
            pointer[8] = true;
            frame = Aggregate(new long[] { 0, 0, 0, 0, 0 }, pointer, new int[34]);
            Check(frame.Touch[8]);
            Check(!frame.Touch[7]);
        }
        // C1 and C2 fold into game sensor C by maximum; later sensors shift down by one.
        {
            var screenClicks = new int[34];
            screenClicks[17] = 1;
            var frame = Aggregate(new long[] { 0, 1L << 16, 0, 1L << 16, 0 }, new bool[35], screenClicks);
            Check(frame.SensorClicks[16] == 1);
            frame = Aggregate(new long[] { 0, 1L << 17, 0, 1L << 17, 0 }, new bool[35], new int[34]);
            Check(frame.SensorClicks[16] == 1);
            Check(frame.SensorClicks[17] == 0);
            frame = Aggregate(new long[] { 0, 1L << 18, 0, 1L << 18, 0 }, new bool[35], new int[34]);
            Check(frame.SensorClicks[17] == 1);
            Check(frame.SensorClicks[16] == 0);
        }
        // Raw index 33 lands on the last of the 33 game sensors without overrunning it.
        {
            var frame = Aggregate(new long[] { 0, 1L << 33, 0, 1L << 33, 0 }, new bool[35], new int[34]);
            Check(frame.Touch[33]);
            Check(frame.SensorClicks.Length == AndroidControllerFrame.LogicalSensorCount);
            Check(frame.SensorClicks[32] == 1);
        }
        // P1 maps to the P1 button by default, or to A4 with its click when the A4 mapping is selected.
        {
            var frame = Aggregate(new long[] { 256, 0, 256, 0, 0 }, new bool[35], new int[34]);
            Check(frame.Buttons[9]);
            Check(!frame.Buttons[3]);
            Check(Array.IndexOf(frame.ButtonClicks, 1) < 0);
            frame = Aggregate(new long[] { 256, 0, 256, 0, 8 }, new bool[35], new int[34]);
            Check(frame.Buttons[3]);
            Check(!frame.Buttons[9]);
            Check(frame.ButtonClicks[3] == 1);
        }
        // Counts add to clicks already recorded this frame, such as those from a button ring.
        {
            var buttonTarget = new int[8];
            buttonTarget[1] = 1;
            var controllerClicks = new int[8];
            controllerClicks[1] = 1;
            AndroidControllerFrame.AccumulateButtonClicks(new int[8], new int[8], controllerClicks, buttonTarget);
            Check(buttonTarget[1] == 2);
        }
        // Without controller input the aggregation equals the stock phone-plus-mouse sum.
        {
            var screenClicks = new int[34];
            var mouseClicks = new int[34];
            for (var i = 0; i < 34; i++)
            {
                screenClicks[i] = i % 3;
                mouseClicks[i] = i % 2;
            }
            var withEmpty = new int[33];
            AndroidControllerFrame.AccumulateSensorClicks(screenClicks, mouseClicks, ReadOnlySpan<int>.Empty, withEmpty);
            var stock = new int[33];
            for (var i = 0; i < 34; i++)
            {
                var clicked = screenClicks[i] + mouseClicks[i];
                if (i == 16)
                {
                    clicked = Math.Max(clicked, screenClicks[17] + mouseClicks[17]);
                    stock[16] += clicked;
                    i++;
                }
                else
                {
                    stock[i < 16 ? i : i - 1] += clicked;
                }
            }
            for (var i = 0; i < 33; i++)
            {
                Check(withEmpty[i] == stock[i]);
            }
            var buttons = new int[8];
            AndroidControllerFrame.AccumulateButtonClicks(new[] { 1, 0, 2, 0, 0, 0, 0, 1 }, new[] { 1, 1, 0, 0, 0, 0, 0, 0 },
                ReadOnlySpan<int>.Empty, buttons);
            Check(buttons[0] == 2 && buttons[1] == 1 && buttons[2] == 2 && buttons[7] == 1 && buttons[3] == 0);
        }
    }

    /// <summary>Checks the production aggregation with non-empty phone, mouse and controller reports.</summary>
    private static void CheckMixedSources()
    {
        // The controller frame is polled exactly once per game frame.
        {
            var controller = new FakeController(new long[] { 0, 0, 0, 0, 0 });
            Read(new FakePointer(), new FakePointer(), controller);
            Check(controller.Polls == 1);
        }
        // Same-zone release on one source while another keeps holding it, for touch and buttons.
        {
            var screen = new FakePointer();
            screen.Touch[6] = true;
            screen.Buttons[0] = true;
            var controller = new FakeController(new long[] { 1, 1L << 6, 1, 1L << 6, 0 });
            var frame = Read(screen, new FakePointer(), controller);
            Check(frame.Touch[6] && frame.Buttons[0]);
            controller.Frame = new long[] { 0, 0, 0, 0, 0 };
            frame = Read(screen, new FakePointer(), controller);
            Check(frame.Touch[6]); // controller released, the phone still holds
            Check(frame.Buttons[0]);
            Check(frame.SensorClicks[6] == 0 && frame.ButtonClicks[0] == 0); // no repeated tap
            screen.Touch[6] = false;
            screen.Buttons[0] = false;
            controller.Frame = new long[] { 1, 1L << 6, 0, 0, 0 };
            frame = Read(screen, new FakePointer(), controller);
            Check(frame.Touch[6] && frame.Buttons[0]); // the phone released, controller still holds
            controller.Frame = new long[] { 0, 0, 0, 0, 0 };
            frame = Read(screen, new FakePointer(), controller);
            Check(!frame.Touch[6] && !frame.Buttons[0]); // both released
        }
        // The mouse holds a zone the controller source releases.
        {
            var mouse = new FakePointer();
            mouse.Touch[20] = true;
            var frame = Read(new FakePointer(), mouse, new FakeController(new long[] { 0, 0, 0, 0, 0 }));
            Check(frame.Touch[20]);
        }
        // Pulses between frames: the phone pulses must be folded in before the mouse read reuses the buffer.
        {
            var screen = new FakePointer();
            screen.TouchHadOn[3] = true;
            screen.ButtonsHadOn[4] = true;
            var mouse = new FakePointer();
            mouse.TouchHadOn[4] = true;
            mouse.ButtonsHadOn[5] = true;
            var frame = Read(screen, mouse, new FakeController(new long[] { 0, 0, 0, 0, 0 }));
            Check(frame.Touch[3]);
            Check(frame.Touch[4]);
            Check(frame.Buttons[4]);
            Check(frame.Buttons[5]);
            Check(!frame.Touch[5] && !frame.Buttons[3]);
        }
        // Non-empty mouse clicks: per index max(phone + mouse, controller); C1/C2 fold by maximum.
        {
            var screen = new FakePointer();
            var mouse = new FakePointer();
            screen.SensorClicks[10] = 1;
            mouse.SensorClicks[10] = 1;
            mouse.SensorClicks[17] = 2;
            mouse.SensorClicks[33] = 1;
            screen.ButtonClicks[1] = 1;
            mouse.ButtonClicks[1] = 1;
            mouse.ButtonClicks[6] = 1;
            var controller = new FakeController(new long[] { 0b1000010, (1L << 10) | (1L << 16), 0b1000010, (1L << 10) | (1L << 16), 0 });
            var frame = Read(screen, mouse, controller);
            Check(frame.SensorClicks[10] == 2); // two pointer taps and one controller edge are two taps
            Check(frame.SensorClicks[16] == 2); // controller C1 = 1, mouse C2 = 2
            Check(frame.SensorClicks[32] == 1); // raw 33 shifts to the last game sensor
            Check(frame.ButtonClicks[1] == 2);
            Check(frame.ButtonClicks[6] == 1); // mouse and controller both 1
            Check(frame.Touch[10] && frame.Touch[16] && !frame.Touch[17]);
            Check(frame.Buttons[1] && frame.Buttons[6]);
        }
    }

    /// <summary>The aggregated input of one simulated frame.</summary>
    private readonly struct AggregatedFrame
    {
        /// <summary>The queued raw touch states.</summary>
        public readonly bool[] Touch;
        /// <summary>The queued button states.</summary>
        public readonly bool[] Buttons;
        /// <summary>The game sensor click counts.</summary>
        public readonly int[] SensorClicks;
        /// <summary>The A1 to A8 click counts.</summary>
        public readonly int[] ButtonClicks;

        /// <summary>Creates an aggregated frame.</summary>
        /// <param name="touch">The queued raw touch states.</param>
        /// <param name="buttons">The queued button states.</param>
        /// <param name="sensorClicks">The game sensor click counts.</param>
        /// <param name="buttonClicks">The A1 to A8 click counts.</param>
        public AggregatedFrame(bool[] touch, bool[] buttons, int[] sensorClicks, int[] buttonClicks)
        {
            Touch = touch;
            Buttons = buttons;
            SensorClicks = sensorClicks;
            ButtonClicks = buttonClicks;
        }
    }

    /// <summary>
    /// Runs one frame with a phone source holding <paramref name="pointerTouch"/>, an idle mouse, and a controller
    /// source returning <paramref name="poll"/>, through the production <see cref="AndroidControllerFrame.ReadPointerFrame"/>.
    /// </summary>
    /// <param name="poll">The simulated Java <c>poll()</c> frame.</param>
    /// <param name="pointerTouch">The phone touch states, 35 transport entries.</param>
    /// <param name="screenClicks">The raw phone touch click counts.</param>
    /// <returns>The aggregated frame.</returns>
    private static AggregatedFrame Aggregate(long[] poll, bool[] pointerTouch, int[] screenClicks)
    {
        var screen = new FakePointer();
        Array.Copy(pointerTouch, screen.Touch, AndroidControllerFrame.TransportSlotCount);
        Array.Copy(screenClicks, screen.SensorClicks, AndroidControllerFrame.RawTouchCount);
        return Read(screen, new FakePointer(), new FakeController(poll));
    }

    /// <summary>Runs one frame through <see cref="AndroidControllerFrame.ReadPointerFrame"/>.</summary>
    /// <param name="screen">The phone source.</param>
    /// <param name="mouse">The mouse source.</param>
    /// <param name="controller">The controller source.</param>
    /// <returns>The aggregated frame.</returns>
    private static AggregatedFrame Read(FakePointer screen, FakePointer mouse, FakeController controller)
    {
        var touch = new bool[AndroidControllerFrame.RawTouchCount];
        var buttons = new bool[AndroidControllerFrame.ButtonStateCount];
        var sensorClicks = new int[AndroidControllerFrame.LogicalSensorCount];
        var buttonClicks = new int[AndroidControllerFrame.ButtonClickCount];
        AndroidControllerFrame.ReadPointerFrame(screen, mouse, controller, touch, buttons, buttonClicks, sensorClicks);
        return new AggregatedFrame(touch, buttons, sensorClicks, buttonClicks);
    }

    /// <summary>A pointer device substitute with fixed held states, pulses and click counts.</summary>
    private sealed class FakePointer : AndroidControllerFrame.IPointerSource
    {
        /// <summary>The held touch states, 35 transport entries.</summary>
        public readonly bool[] Touch = new bool[AndroidControllerFrame.TransportSlotCount];
        /// <summary>The touch pulses of the frame.</summary>
        public readonly bool[] TouchHadOn = new bool[AndroidControllerFrame.TransportSlotCount];
        /// <summary>The held button states.</summary>
        public readonly bool[] Buttons = new bool[AndroidControllerFrame.ButtonStateCount];
        /// <summary>The button pulses of the frame.</summary>
        public readonly bool[] ButtonsHadOn = new bool[AndroidControllerFrame.ButtonStateCount];
        /// <summary>The raw touch click counts, writable by the checks.</summary>
        public readonly int[] SensorClicks = new int[AndroidControllerFrame.RawTouchCount];
        /// <summary>The A1 to A8 click counts, writable by the checks.</summary>
        public readonly int[] ButtonClicks = new int[AndroidControllerFrame.ButtonClickCount];

        /// <inheritdoc/>
        ReadOnlySpan<int> AndroidControllerFrame.IPointerSource.SensorClicks => SensorClicks;
        /// <inheritdoc/>
        ReadOnlySpan<int> AndroidControllerFrame.IPointerSource.ButtonClicks => ButtonClicks;

        /// <inheritdoc/>
        public void ReadTouch(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff)
        {
            Copy(Touch, TouchHadOn, states, hadOn, hadOff);
        }

        /// <inheritdoc/>
        public void ReadButtons(Span<bool> states, Span<bool> hadOn, Span<bool> hadOff)
        {
            Copy(Buttons, ButtonsHadOn, states, hadOn, hadOff);
        }

        /// <summary>Writes a snapshot the way a device does: held state, pulses, and released slots.</summary>
        /// <param name="held">The held states.</param>
        /// <param name="pulsed">The pulses.</param>
        /// <param name="states">Receives the held states.</param>
        /// <param name="hadOn">Receives the pulses.</param>
        /// <param name="hadOff">Receives the released slots.</param>
        private static void Copy(bool[] held, bool[] pulsed, Span<bool> states, Span<bool> hadOn, Span<bool> hadOff)
        {
            for (var i = 0; i < held.Length; i++)
            {
                states[i] = held[i];
                hadOn[i] = pulsed[i] || held[i];
                hadOff[i] = !held[i];
            }
        }
    }

    /// <summary>A controller cabinet substitute that merges a fixed Java frame and counts its polls.</summary>
    private sealed class FakeController : AndroidControllerFrame.IControllerSource
    {
        /// <summary>Creates a substitute returning <paramref name="frame"/>.</summary>
        /// <param name="frame">The simulated Java <c>poll()</c> frame.</param>
        public FakeController(long[] frame)
        {
            Frame = frame;
        }

        /// <summary>Gets or sets the simulated Java <c>poll()</c> frame.</summary>
        public long[] Frame { get; set; }
        /// <summary>Gets the number of polls.</summary>
        public int Polls { get; private set; }

        /// <inheritdoc/>
        public void Poll(Span<bool> touch, Span<bool> buttons, Span<int> touchClicks, Span<int> buttonClicks)
        {
            Polls++;
            AndroidControllerFrame.Merge(Frame, touch, buttons, touchClicks, buttonClicks);
        }
    }
}
