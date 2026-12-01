using Cysharp.Text;
using MajdataPlay.Diagnostics;
using MajdataPlay.Numerics;
using MajdataPlay.Utils;
using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Profiling;
#nullable enable
namespace MajdataPlay.IO
{
    internal static partial class InputManager
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void UpdateButtonState()
        {
            Profiler.BeginSample("InputManager.OnPreUpdate.UpdateButtonState");
            var buttons = _buttons.Span;
            var now = MajTimeline.UnscaledTime;
            
            Span<SwitchStatus> newStates = stackalloc SwitchStatus[12];
            Span<long> newTicks = stackalloc long[12];
            newTicks.Clear();
            Array.Clear(_btnClickTicksInThisFrame, 0, _btnClickTicksInThisFrame.Length);

            while (_buttonRingInputBuffer.TryDequeue(out var report))
            {
                var index = report.Index;
                if (!index.InRange(0, 11))
                {
                    continue;
                }
                newStates[index] |= report.State;
                if (report.State == SwitchStatus.On && report.Timestamp != 0)
                {
                    newTicks[index] = Earliest(newTicks[index], report.Timestamp);
                }
            }

#if UNITY_STANDALONE || UNITY_ANDROID || UNITY_IOS
            for (var i = 0; i < 12; i++)
            {
                var state = (ButtonRing.IsOn(i) || ButtonRing.IsHadOn(i)) ? SwitchStatus.On : SwitchStatus.Off;
                newStates[i] |= state;
                var pressTicks = ButtonRing.GetPressTicks(i);
                if (pressTicks != 0)
                {
                    newTicks[i] = Earliest(newTicks[i], pressTicks);
                }
            }
#endif

            for (var i = 0; i < 12; i++)
            {
                var button = buttons[i];
                var oldState = button.State;
                var newState = newStates[i];

                if (oldState == newState)
                {
                    continue;
                }
                if (_isBtnDebounceEnabled)
                {
                    if (JitterDetect(button.Zone, now))
                    {
                        continue;
                    }
                    _btnLastTriggerTimes[i] = now;
                }
                button.State = newState;
                MajDebug.LogDebug(ZString.Format("Key \"{0}\": {1}", button.BindingKey, newState));
                var msg = new InputEventArgs()
                {
                    BZone = button.Zone,
                    OldStatus = oldState,
                    Status = newState,
                    IsButton = true
                };
                button.PushEvent(msg);
                PushEvent(msg);
                if (oldState == SwitchStatus.Off && newState == SwitchStatus.On)
                {
                    _btnClickTicksInThisFrame[i] = newTicks[i];
                }
            }
            // The pointer path counts clicks per contact, so a click can exist without an aggregate state change.
            for (var i = 0; i < 12; i++)
            {
                _btnClickTicksInThisFrame[i] = Earliest(_btnClickTicksInThisFrame[i], _pointerButtonClickTicks[i]);
            }
            Profiler.EndSample();
        }
        public static void BindButton(EventHandler<InputEventArgs> checker, ButtonZone zone)
        {
            var button = GetButton(zone);
            if (button == null)
            {
                throw new Exception($"{zone} Button not found.");
            }
            button.AddSubscriber(checker);
        }
        public static void UnbindButton(EventHandler<InputEventArgs> checker, ButtonZone zone)
        {
            var button = GetButton(zone);
            if (button == null)
            {
                throw new Exception($"{zone} Button not found.");
            }
            button.RemoveSubscriber(checker);
        }
    }
}
