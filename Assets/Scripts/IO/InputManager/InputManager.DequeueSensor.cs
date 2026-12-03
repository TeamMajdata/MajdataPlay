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
        /// <summary>Merges the device snapshot into pointer input and publishes accepted sensor state changes.</summary>
        /// <param name="newStates">The 34 physical pointer sensor states to merge and compact in place.</param>
        /// <param name="newTicks">The 34 physical pointer press timestamps to merge and compact in place.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void UpdateSensorState(Span<SwitchStatus> newStates, Span<long> newTicks)
        {
            Profiler.BeginSample("InputManager.OnPreUpdate.UpdateSensorState");
            var sensors = _sensors.Span;
            var now = MajTimeline.UnscaledTime;
            var sensorStates = _sensorStates.Span;

#if UNITY_STANDALONE
            var readPanel = true;
#elif UNITY_ANDROID
            // The Android player only binds a touch panel during a USB controller session.
            var readPanel = TouchPanel.HasDevice;
#endif
            for (var i = 0; i < 34; i++)
            {
#if UNITY_STANDALONE || UNITY_ANDROID
                if (readPanel)
                {
                    var state = TouchPanel.IsOn(i) || TouchPanel.IsHadOn(i);
                    newStates[i] |= state ? SwitchStatus.On : SwitchStatus.Off;
                    var pressTicks = TouchPanel.GetPressTicks(i);
                    if (pressTicks != 0)
                    {
                        newTicks[i] = Earliest(newTicks[i], pressTicks);
                    }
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
