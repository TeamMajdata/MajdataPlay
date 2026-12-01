using Cysharp.Text;
using MajdataPlay.Collections;
using MajdataPlay.Diagnostics;
using MajdataPlay.Extensions;
using MajdataPlay.Numerics;
using MajdataPlay.Utils;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.Profiling;
#nullable enable
namespace MajdataPlay.IO
{
    internal static partial class InputManager
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void UpdateSensorState()
        {
            Profiler.BeginSample("InputManager.OnPreUpdate.UpdateSensorState");
            var sensors = _sensors.Span;
            var now = MajTimeline.UnscaledTime;
            var sensorStates = _sensorStates.Span;
            Span<SwitchStatus> newStates = stackalloc SwitchStatus[34];
            Span<long> newTicks = stackalloc long[34];
            newTicks.Clear();
            Array.Clear(_sensorClickTicksInThisFrame, 0, _sensorClickTicksInThisFrame.Length);

            while (_touchPanelInputBuffer.TryDequeue(out var report))
            {
                var index = report.Index;
                if (!index.InRange(0, 33))
                {
                    continue;
                }

                newStates[index] |= report.State;
                if (report.State == SwitchStatus.On && report.Timestamp != 0)
                {
                    newTicks[index] = Earliest(newTicks[index], report.Timestamp);
                }
            }

            for (var i = 0; i < 34; i++)
            {
#if UNITY_STANDALONE
                var state = TouchPanel.IsOn(i) || TouchPanel.IsHadOn(i);
                newStates[i] |= state ? SwitchStatus.On : SwitchStatus.Off;
                var pressTicks = TouchPanel.GetPressTicks(i);
                if (pressTicks != 0)
                {
                    newTicks[i] = Earliest(newTicks[i], pressTicks);
                }
#endif
                sensorStates[i] = newStates[i] is SwitchStatus.On;
            }

            var C = newStates[16] | newStates[17];
            newStates[16] = C;
            newTicks[16] = Earliest(newTicks[16], newTicks[17]);
            newStates.Slice(18).CopyTo(newStates.Slice(17));
            newTicks.Slice(18).CopyTo(newTicks.Slice(17));
            newStates = newStates.Slice(0, 33);
            newTicks = newTicks.Slice(0, 33);

            for (var i = 0; i < 33; i++)
            {
                var sensor = sensors[i];
                var sensorArea = sensor.Area;

                if (sensor is null)
                {
                    MajDebug.LogError($"{i}# Sensor instance is null");
                    continue;
                }
                var oldState = sensor.State;
                var newState = newStates[i];

                if (oldState == newState)
                {
                    continue;
                }              
                if (_isSensorDebounceEnabled && i.InRange(0, 32))
                {
                    if (JitterDetect(sensorArea, now))
                    {
                        continue;
                    }
                    _sensorLastTriggerTimes[i] = now;
                }

                MajDebug.LogDebug(ZString.Format("Sensor \"{0}\": {1}", sensor.Area, newState));
                sensor.State = newState;
                var msg = new InputEventArgs()
                {
                    SArea = sensor.Area,
                    OldStatus = oldState,
                    Status = newState,
                    IsButton = false
                };
                sensor.PushEvent(msg);
                PushEvent(msg);
                if (oldState == SwitchStatus.Off && newState == SwitchStatus.On)
                {
                    _sensorClickTicksInThisFrame[i] = newTicks[i];
                }
            }
            // The pointer path counts clicks per contact, so a click can exist without an aggregate state change. Slot
            // 16 is the merged C area and every slot after it is shifted back by the C1/C2 merge.
            for (var i = 0; i < 33; i++)
            {
                var ticks = i == 16
                    ? Earliest(_pointerSensorClickTicks[16], _pointerSensorClickTicks[17])
                    : _pointerSensorClickTicks[i <= 16 ? i : i + 1];
                _sensorClickTicksInThisFrame[i] = Earliest(_sensorClickTicksInThisFrame[i], ticks);
            }
            Profiler.EndSample();
        }
        static void SetSensorState(SensorArea type,SwitchStatus nState)
        {
            var sensors = _sensors.Span;
            var sensor = sensors[(int)type];
            if (sensor is null)
            {
                throw new Exception($"{type} Sensor not found.");
            }
            var oState = sensor.State;
            sensor.State = nState;

            if (oState != nState)
            {
                MajDebug.LogDebug($"Sensor \"{sensor.Area}\": {nState}");
                sensor.State = nState;
                var msg = new InputEventArgs()
                {
                    SArea = sensor.Area,
                    OldStatus = oState,
                    Status = nState,
                    IsButton = false
                };
                sensor.PushEvent(msg);
                PushEvent(msg);
            }
        }
        public static void BindSensor(EventHandler<InputEventArgs> checker, SensorArea sType)
        {
            var sensors = _sensors.Span;
            var sensor = sensors.Find(x => x?.Area == sType);
            if (sensor is null)
            {
                throw new Exception($"{sType} Sensor not found.");
            }
            sensor.AddSubscriber(checker);
        }
        public static void UnbindSensor(EventHandler<InputEventArgs> checker, SensorArea sType)
        {
            var sensors = _sensors.Span;
            var sensor = sensors.Find(x => x?.Area == sType);
            if (sensor is null)
            {
                throw new Exception($"{sType} Sensor not found.");
            }
            sensor.RemoveSubscriber(checker);
        }
    }
}
