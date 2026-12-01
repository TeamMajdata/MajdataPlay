#nullable enable
using System;
using MajdataPlay.IO.AndroidController;

/// <summary>
/// Regression checks for <see cref="AndroidControllerInputState"/> and <see cref="AndroidControllerFrame"/>: exact held
/// state, observed on/off, latched clicks, the C1/C2 fold and the pointer/controller click arbitration. Runs from the
/// standalone FrameMerge harness, so it must not depend on Unity.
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
            throw new Exception("Frame check " + s_checks);
        }
    }

    /// <summary>Runs every frame check and prints the count.</summary>
    /// <exception cref="Exception">A check failed.</exception>
    public static void Run()
    {
        s_checks = 0;
        CheckHeldAndPulsed();
        CheckButtons();
        CheckMalformed();
        CheckReports();
        CheckCenterClickCount();
        CheckRandomReportSequences();
        CheckClickMerge();
        Console.WriteLine("FrameMerge: " + s_checks + " checks passed");
    }

    /// <summary>Builds a Java input frame.</summary>
    /// <param name="heldButtons">The buttons held now.</param>
    /// <param name="heldTouch">The physical touch held now.</param>
    /// <param name="buttonEdges">The button rising edges.</param>
    /// <param name="touchEdges">The touch rising edges.</param>
    /// <returns>The frame.</returns>
    private static long[] Frame(long heldButtons, long heldTouch, long buttonEdges, long touchEdges)
    {
        return new[] { heldButtons | buttonEdges, heldTouch | touchEdges, buttonEdges, touchEdges, 3, heldButtons, heldTouch };
    }

    /// <summary>Checks held touch, a held touch without a repeated click, and a press released before the read.</summary>
    private static void CheckHeldAndPulsed()
    {
        for (var i = 0; i < AndroidControllerFrame.RawTouchCount; i++)
        {
            var state = new AndroidControllerInputState();
            Check(state.ApplyFrame(Frame(0, 1L << i, 0, 1L << i)));
            Check(state.TouchStates[i] && state.TouchHadOn[i] && state.TouchClicks[i] == 1);
            state.ApplyFrame(Frame(0, 1L << i, 0, 0));
            Check(state.TouchStates[i] && !state.TouchHadOff[i] && state.TouchClicks[i] == 0);
            state.ApplyFrame(Frame(0, 0, 0, 1L << i));
            Check(!state.TouchStates[i] && state.TouchHadOn[i] && state.TouchHadOff[i] && state.TouchClicks[i] == 1);
            state.ApplyFrame(Frame(0, 0, 0, 0));
            Check(!state.TouchHadOn[i] && state.TouchHadOff[i] && state.TouchClicks[i] == 0);
        }
    }

    /// <summary>Checks the ring buttons and the P1 switch at button index 9.</summary>
    private static void CheckButtons()
    {
        for (var i = 0; i < AndroidControllerFrame.ButtonClickCount; i++)
        {
            var state = new AndroidControllerInputState();
            state.ApplyFrame(Frame(1L << i, 0, 1L << i, 0));
            Check(state.ButtonStates[i] && state.ButtonClicks[i] == 1);
            state.ApplyFrame(Frame(0, 0, 1L << i, 0));
            Check(!state.ButtonStates[i] && state.ButtonHadOn[i] && state.ButtonClicks[i] == 1);
        }
        var p1 = new AndroidControllerInputState();
        p1.ApplyFrame(Frame(1L << AndroidControllerFrame.P1Bit, 0, 1L << AndroidControllerFrame.P1Bit, 0));
        Check(p1.ButtonStates[AndroidControllerFrame.P1ButtonIndex]);
        Check(!p1.ButtonStates[3] && !p1.ButtonStates[8] && !p1.ButtonStates[10] && !p1.ButtonStates[11]);
    }

    /// <summary>Checks that malformed frames are rejected and the 35th slot stays released.</summary>
    private static void CheckMalformed()
    {
        var state = new AndroidControllerInputState();
        Check(!state.ApplyFrame(null));
        Check(!state.ApplyFrame(new long[5]));
        state.ApplyFrame(Frame(-1L, -1L, -1L, -1L));
        Check(!state.TouchStates[AndroidControllerFrame.TransportSlotCount - 1]);
        Check(state.TouchHadOff[AndroidControllerFrame.TransportSlotCount - 1]);
        state.Release();
        Check(!state.TouchStates[0] && state.TouchHadOff[0] && state.ButtonHadOff[0] && state.TouchClicks[0] == 0);
    }

    /// <summary>Checks the HID report path: taps inside a batch and the C1/C2 slide.</summary>
    private static void CheckReports()
    {
        var state = new AndroidControllerInputState();
        var touch = new bool[AndroidControllerFrame.RawTouchCount];
        var buttons = new bool[AndroidControllerFrame.ButtonStateCount];
        state.BeginObservations();
        for (var n = 0; n < 3; n++)
        {
            touch[9] = true;
            buttons[4] = true;
            state.Observe(touch, buttons);
            touch[9] = false;
            buttons[4] = false;
            state.Observe(touch, buttons);
        }
        state.EndObservations();
        Check(state.TouchClicks[9] == 3 && !state.TouchStates[9] && state.TouchHadOn[9] && state.TouchHadOff[9]);
        Check(state.ButtonClicks[4] == 3 && !state.ButtonStates[4]);

        state.BeginObservations();
        touch[AndroidControllerFrame.RawC1Index] = true;
        state.Observe(touch, buttons);
        touch[AndroidControllerFrame.RawC2Index] = true;
        touch[AndroidControllerFrame.RawC1Index] = false;
        state.Observe(touch, buttons);
        state.EndObservations();
        var logical = new int[AndroidControllerFrame.LogicalSensorCount];
        AndroidControllerFrame.MergeSensorClicks(state.TouchClicks, logical);
        Check(logical[AndroidControllerFrame.RawC1Index] == 1);

        state.BeginObservations();
        touch[AndroidControllerFrame.RawC2Index] = false;
        state.Observe(touch, buttons);
        touch[AndroidControllerFrame.RawC1Index] = true;
        state.Observe(touch, buttons);
        state.EndObservations();
        logical = new int[AndroidControllerFrame.LogicalSensorCount];
        AndroidControllerFrame.MergeSensorClicks(state.TouchClicks, logical);
        Check(logical[AndroidControllerFrame.RawC1Index] == 1);

        state.BeginObservations();
        state.EndObservations();
        Check(state.TouchStates[AndroidControllerFrame.RawC1Index] && !state.TouchHadOff[AndroidControllerFrame.RawC1Index]);

        // Releasing C1 and pressing C2 inside one batch is two presses of C; a held slide over C1 and C2 is one.
        state.Release();
        state.BeginObservations();
        Array.Clear(touch, 0, touch.Length);
        touch[AndroidControllerFrame.RawC1Index] = true;
        state.Observe(touch, buttons);
        touch[AndroidControllerFrame.RawC1Index] = false;
        state.Observe(touch, buttons);
        touch[AndroidControllerFrame.RawC2Index] = true;
        state.Observe(touch, buttons);
        state.EndObservations();
        logical = new int[AndroidControllerFrame.LogicalSensorCount];
        AndroidControllerFrame.MergeSensorClicks(state.TouchClicks, logical);
        Check(logical[AndroidControllerFrame.RawC1Index] == 2);
        state.Release();
        state.BeginObservations();
        Array.Clear(touch, 0, touch.Length);
        touch[AndroidControllerFrame.RawC1Index] = true;
        state.Observe(touch, buttons);
        touch[AndroidControllerFrame.RawC2Index] = true;
        state.Observe(touch, buttons);
        touch[AndroidControllerFrame.RawC1Index] = false;
        state.Observe(touch, buttons);
        state.EndObservations();
        logical = new int[AndroidControllerFrame.LogicalSensorCount];
        AndroidControllerFrame.MergeSensorClicks(state.TouchClicks, logical);
        Check(logical[AndroidControllerFrame.RawC1Index] == 1);
    }

    /// <summary>
    /// Checks the Oniimai center press count of a Java frame: C1, release, C2 between two reads latches both edges once
    /// and is two clicks of C; sliding C1, C1+C2, C2 is one; a frame without the count keeps the folded edges.
    /// </summary>
    private static void CheckCenterClickCount()
    {
        var c1 = 1L << AndroidControllerFrame.RawC1Index;
        var c2 = 1L << AndroidControllerFrame.RawC2Index;
        var tapThenTap = Frame(0, c2, 0, c1 | c2);
        tapThenTap[AndroidControllerFrame.StatusIndex] |= 2L << AndroidControllerFrame.CenterClicksShift;
        Check(AndroidControllerFrame.CenterClicks(tapThenTap) == 2);
        Check((tapThenTap[AndroidControllerFrame.StatusIndex] & AndroidControllerFrame.TouchConnectedFlag) != 0);
        var state = new AndroidControllerInputState();
        Check(state.ApplyFrame(tapThenTap));
        var logical = new int[AndroidControllerFrame.LogicalSensorCount];
        AndroidControllerFrame.MergeSensorClicks(state.TouchClicks, logical);
        Check(logical[AndroidControllerFrame.RawC1Index] == 2 && state.TouchStates[AndroidControllerFrame.RawC2Index]);

        var slide = Frame(0, c2, 0, c1);
        slide[AndroidControllerFrame.StatusIndex] |= 1L << AndroidControllerFrame.CenterClicksShift;
        state = new AndroidControllerInputState();
        Check(state.ApplyFrame(slide));
        logical = new int[AndroidControllerFrame.LogicalSensorCount];
        AndroidControllerFrame.MergeSensorClicks(state.TouchClicks, logical);
        Check(logical[AndroidControllerFrame.RawC1Index] == 1);

        var legacy = Frame(0, 0, 0, c1 | c2);
        Check(AndroidControllerFrame.CenterClicks(legacy) == 0);
        state = new AndroidControllerInputState();
        Check(state.ApplyFrame(legacy));
        logical = new int[AndroidControllerFrame.LogicalSensorCount];
        AndroidControllerFrame.MergeSensorClicks(state.TouchClicks, logical);
        Check(logical[AndroidControllerFrame.RawC1Index] == 1);
    }

    /// <summary>
    /// Replays random report sequences and checks the invariants: the held state equals the last report, every report
    /// state is observed, clicks equal the rising edges outside the center, and the C1 slot counts every report in which
    /// C1 or C2 becomes held while neither was held, so the C2 slot never counts.
    /// </summary>
    private static void CheckRandomReportSequences()
    {
        var random = new Random(4644);
        var state = new AndroidControllerInputState();
        var previous = new bool[AndroidControllerFrame.RawTouchCount];
        for (var frame = 0; frame < 200; frame++)
        {
            var reports = random.Next(0, 5);
            var expectedClicks = new int[AndroidControllerFrame.RawTouchCount];
            var on = new bool[AndroidControllerFrame.RawTouchCount];
            var off = new bool[AndroidControllerFrame.RawTouchCount];
            var touch = new bool[AndroidControllerFrame.RawTouchCount];
            var buttons = new bool[AndroidControllerFrame.ButtonStateCount];
            state.BeginObservations();
            for (var r = 0; r < reports; r++)
            {
                for (var i = 0; i < touch.Length; i++)
                {
                    touch[i] = random.Next(4) == 0;
                }
                var previousC = previous[AndroidControllerFrame.RawC1Index] || previous[AndroidControllerFrame.RawC2Index];
                var nowC = touch[AndroidControllerFrame.RawC1Index] || touch[AndroidControllerFrame.RawC2Index];
                if (nowC && !previousC)
                {
                    expectedClicks[AndroidControllerFrame.RawC1Index]++;
                }
                for (var i = 0; i < touch.Length; i++)
                {
                    var rising = touch[i] && !previous[i];
                    var center = i == AndroidControllerFrame.RawC1Index || i == AndroidControllerFrame.RawC2Index;
                    if (rising && !center)
                    {
                        expectedClicks[i]++;
                    }
                    on[i] |= touch[i];
                    off[i] |= !touch[i];
                    previous[i] = touch[i];
                }
                state.Observe(touch, buttons);
            }
            state.EndObservations();
            for (var i = 0; i < AndroidControllerFrame.RawTouchCount; i++)
            {
                Check(state.TouchStates[i] == previous[i]);
                Check(state.TouchClicks[i] == expectedClicks[i]);
                if (reports > 0)
                {
                    Check(state.TouchHadOn[i] == on[i] && state.TouchHadOff[i] == off[i]);
                }
                else
                {
                    Check(state.TouchHadOn[i] == previous[i] && state.TouchHadOff[i] == !previous[i]);
                }
            }
        }
    }

    /// <summary>Checks the click arbitration against a direct per-index reference.</summary>
    private static void CheckClickMerge()
    {
        var random = new Random(3235);
        for (var round = 0; round < 200; round++)
        {
            var controller = new int[AndroidControllerFrame.RawTouchCount];
            var pointer = new int[AndroidControllerFrame.LogicalSensorCount];
            for (var i = 0; i < controller.Length; i++)
            {
                controller[i] = random.Next(3);
            }
            for (var i = 0; i < pointer.Length; i++)
            {
                pointer[i] = random.Next(3);
            }
            var expected = (int[])pointer.Clone();
            for (var i = 0; i < AndroidControllerFrame.RawTouchCount; i++)
            {
                if (i == AndroidControllerFrame.RawC2Index)
                {
                    continue;
                }
                var clicks = i == AndroidControllerFrame.RawC1Index
                    ? Math.Max(controller[i], controller[AndroidControllerFrame.RawC2Index]) : controller[i];
                var logical = i < AndroidControllerFrame.RawC2Index ? i : i - 1;
                expected[logical] = Math.Max(expected[logical], clicks);
            }
            AndroidControllerFrame.MergeSensorClicks(controller, pointer);
            for (var i = 0; i < pointer.Length; i++)
            {
                Check(pointer[i] == expected[i]);
            }

            var buttonController = new int[AndroidControllerFrame.ButtonClickCount];
            var buttonPointer = new int[AndroidControllerFrame.ButtonClickCount];
            for (var i = 0; i < buttonController.Length; i++)
            {
                buttonController[i] = random.Next(3);
                buttonPointer[i] = random.Next(3);
            }
            var buttonExpected = new int[AndroidControllerFrame.ButtonClickCount];
            for (var i = 0; i < buttonExpected.Length; i++)
            {
                buttonExpected[i] = Math.Max(buttonController[i], buttonPointer[i]);
            }
            AndroidControllerFrame.MergeButtonClicks(buttonController, buttonPointer);
            for (var i = 0; i < buttonPointer.Length; i++)
            {
                Check(buttonPointer[i] == buttonExpected[i]);
            }
        }
    }
}
