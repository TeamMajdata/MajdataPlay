using MajdataPlay.Utils;
using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Unity.IL2CPP.CompilerServices;
using UnityEngine;
#nullable enable
namespace MajdataPlay.IO
{
    [Il2CppSetOption(Option.NullChecks, false)]
    [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
    internal static class CabinetLed
    {
        public static bool IsEnabled
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get; private set; } = false;
        public static bool IsConnected
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get;
            private set;
        }

        static TimeSpan _lastUpdateTime = TimeSpan.Zero;
        static Led _cabinetLight;

        readonly static Color[] _ledColors = new Color[8];
        readonly static Led[] _ledRingDevices = new Led[8];
        
        readonly static LedCommonUpdateFunction[] _ledCommFuncs = new LedCommonUpdateFunction[9];
        readonly static LedLinearUpdateFunction[] _ledLinearFuncs = new LedLinearUpdateFunction[9];
        readonly static LedSineUpdateFunction[] _ledSineFuncs = new LedSineUpdateFunction[9];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Init()
        {
#if UNITY_STANDALONE
            IsEnabled = MajEnv.SystemSettings.IO.OutputDevice.Led.Enable;
#else
            IsEnabled = false;
#endif
            var ledDevices = _ledRingDevices;
            var ledCommFuncs = _ledCommFuncs;
            var ledLinearFuncs = _ledLinearFuncs;
            var ledSineFuncs = _ledSineFuncs;

            for (var i = 0; i < 8; i++)
            {
                ledCommFuncs[i] = new();
                ledLinearFuncs[i] = new();
                ledSineFuncs[i] = new();
                ledDevices[i] = new(ledCommFuncs[i])
                {
                    Index = i,
                };
            }
            ledCommFuncs[8] = new();
            ledLinearFuncs[8] = new();
            ledSineFuncs[8] = new();
            _cabinetLight = new(ledCommFuncs[8])
            {
                Index = 8,
            };
            if (!IsEnabled)
            {
                for (var i = 0; i < 9; i++)
                {
                    ledCommFuncs[i].SetColor(Color.black);
                }
            }
        }

        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void OnLateUpdate()
        {
#if UNITY_ANDROID
            // Android lights only run with the USB controller session; skip timing, colors and output entirely.
            if (!IsEnabled)
            {
                return;
            }
#endif
            var ledDevices = _ledRingDevices;
            var ledColors = _ledColors;
            var currentTime = MajTimeline.UnscaledTime;
            var deltaMs = (float)(currentTime - _lastUpdateTime).TotalMilliseconds;
            _lastUpdateTime = currentTime;
            for (var i = 0; i < 8; i++)
            {
                var device = ledDevices[i];
                var func = device.UpdateFunction;

                func.Update(deltaMs);
                ledColors[i] = device.Color;
            }
            _cabinetLight.UpdateFunction.Update(deltaMs);
            OutputManager.SetLedRingColorData(ledColors);
            OutputManager.SetCabinetLightBrightness(_cabinetLight.Color.grayscale);
            DummyLedRenderer.SetLedRingColorData(ledColors);
        }
#if UNITY_ANDROID
        /// <summary>
        /// Enables the cabinet lighting while an Android USB controller session is active. Enabling starts like an
        /// enabled standalone cabinet, with the ring and the cabinet light white at full brightness until the game sets
        /// its own lights, because the scenes only set them on their next transition. Disabling turns every light black
        /// and clears the ring preview. Either way every effect of the previous session ends, including a timed color
        /// that is still running, so the next session never resumes it.
        /// </summary>
        /// <param name="enabled">Whether a controller session is active.</param>
        internal static void SetAndroidUsbControllerEnabled(bool enabled)
        {
            IsEnabled = enabled;
            if (enabled)
            {
                _lastUpdateTime = MajTimeline.UnscaledTime;
            }
            var color = enabled ? Color.white : Color.black;
            for (var i = 0; i < 9; i++)
            {
                _ledCommFuncs[i].Restart(color);
                _ledLinearFuncs[i].Restart(color);
                _ledSineFuncs[i].Restart(color);
            }
            for (var i = 0; i < 8; i++)
            {
                _ledRingDevices[i].UpdateFunction = _ledCommFuncs[i];
            }
            _cabinetLight.UpdateFunction = _ledCommFuncs[8];
            if (!enabled)
            {
                // OnLateUpdate stops while disabled, so the preview would otherwise keep the last session's colors.
                for (var i = 0; i < _ledColors.Length; i++)
                {
                    _ledColors[i] = Color.black;
                }
                DummyLedRenderer.SetLedRingColorData(_ledColors);
            }
        }
#endif
        #region Cabinet light
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetCabinetLight(byte brightness)
        {
            SetCabinetLight(brightness / 255f);
        }

        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetCabinetLight(float brightness)
        {
            if (!IsEnabled)
            {
                return;
            }
            var func = _ledCommFuncs[8];
            func.SetColor(Color.white * Mathf.Clamp01(brightness));
            _cabinetLight.UpdateFunction = func;
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        public static void SetCabinetLightSineFunc(float brightness, long T_Ms, float phi = 0.5f)
        {
            if (!IsEnabled)
            {
                return;
            }
            SetCabinetLightSineFunc(brightness, TimeSpan.FromMilliseconds(T_Ms), phi);
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        public static void SetCabinetLightSineFunc(float brightness, TimeSpan T, float phi = 0.5f)
        {
            if (!IsEnabled)
            {
                return;
            }
            var func = _ledSineFuncs[8];
            func.SetSineFunc(Color.white * Mathf.Clamp01(brightness), T, phi);
            _cabinetLight.UpdateFunction = func;
        }
        #endregion
        #region Led ring
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetAllLight(Color lightColor)
        {
            if (!IsEnabled)
            {
                return;
            }
            for (var i = 0; i < 8; i++)
            {
                var func = _ledCommFuncs[i];
                func.SetColor(lightColor);
                _ledRingDevices[i].UpdateFunction = func;
            }
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetAllLightLinearTo(Color from, Color to, long durationMs)
        {
            if (!IsEnabled)
            {
                return;
            }
            SetAllLightLinearTo(from, to, TimeSpan.FromMilliseconds(durationMs));
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetAllLightLinearTo(Color from, Color to, TimeSpan duration)
        {
            if (!IsEnabled)
            {
                return;
            }
            for (var i = 0; i < 8; i++)
            {
                var func = _ledLinearFuncs[i];
                func.LinearTo(from, to, duration);
                _ledRingDevices[i].UpdateFunction = func;
            }
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetAllLightSineFunc(Color color, long T_Ms, float phi = 0.5f)
        {
            if (!IsEnabled)
            {
                return;
            }
            SetAllLightSineFunc(color, TimeSpan.FromMilliseconds(T_Ms), phi);
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetAllLightSineFunc(Color color, TimeSpan T, float phi = 0.5f)
        {
            if (!IsEnabled)
            {
                return;
            }
            for (var i = 0; i < 8; i++)
            {
                var func = _ledSineFuncs[i];
                func.SetSineFunc(color, T, phi);
                _ledRingDevices[i].UpdateFunction = func;
            }
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void SetAllLightUpdateFunc(ReadOnlySpan<ILedUpdateFunction> funcs)
        {
            if (!IsEnabled)
            {
                return;
            }
            if(funcs.Length < 8)
            {
                throw new ArgumentException("funcs must contain at least one function per button (8)", nameof(funcs));
            }
            for (var i = 0; i < 8; i++)
            {
                _ledRingDevices[i].UpdateFunction = funcs[i];
            }
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        public static void SetButtonLight(Color lightColor, int button)
        {
            if (!IsEnabled)
            {
                return;
            }
            var func = _ledCommFuncs[button];
            func.SetColor(lightColor);
            _ledRingDevices[button].UpdateFunction = func;
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        public static void SetButtonLightWithTimeout(Color lightColor, int button, long durationMs = 500)
        {
            if (!IsEnabled)
            {
                return;
            }
            var func = _ledCommFuncs[button];
            func.SetColor(lightColor, durationMs);
            _ledRingDevices[button].UpdateFunction = func;
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        public static void SetButtonLightWithTimeout(Color lightColor, int button, TimeSpan duration)
        {
            if (!IsEnabled)
            {
                return;
            }
            var func = _ledCommFuncs[button];
            func.SetColor(lightColor, duration);
            _ledRingDevices[button].UpdateFunction = func;
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        public static void LinearTo(int button, Color from, Color to, long durationMs)
        {
            if (!IsEnabled)
            {
                return;
            }
            LinearTo(button, from, to, TimeSpan.FromMilliseconds(durationMs));
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        public static void LinearTo(int button, Color from, Color to, TimeSpan duration)
        {
            if (!IsEnabled)
            {
                return;
            }
            var func = _ledLinearFuncs[button];
            func.LinearTo(from, to, duration);
            _ledRingDevices[button].UpdateFunction = func;
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        public static void SetSineFunc(int button, Color color, long T_Ms, float phi = 0.5f)
        {
            if (!IsEnabled)
            {
                return;
            }
            SetSineFunc(button, color, TimeSpan.FromMilliseconds(T_Ms), phi);
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        public static void SetSineFunc(int button, Color color, TimeSpan T, float phi = 0.5f)
        {
            if (!IsEnabled)
            {
                return;
            }
            var func = _ledSineFuncs[button];
            func.SetSineFunc(color, T, phi);
            _ledRingDevices[button].UpdateFunction = func;
        }
        [Conditional("UNITY_STANDALONE")]
#if UNITY_ANDROID && !UNITY_EDITOR
        [Conditional("UNITY_ANDROID")]
#endif
        public static void SetUpdateFunc(int button, ILedUpdateFunction func)
        {
            if (!IsEnabled)
            {
                return;
            }
            if(func is null)
            {
                throw new ArgumentNullException(nameof(func));
            }
            _ledRingDevices[button].UpdateFunction = func;
        }
        #endregion

        [Il2CppSetOption(Option.NullChecks, false)]
        [Il2CppSetOption(Option.ArrayBoundsChecks, false)]
        class Led
        {
            public int Index { get; init; } = 0;
            public Color Color
            {
                get
                {
                    return _updateFunction.Current;
                }
            }
            public ILedUpdateFunction UpdateFunction
            {
                get
                {
                    return _updateFunction;
                }
                set
                {
                    _updateFunction = value;
                }
            }

            ILedUpdateFunction _updateFunction;

            public Led(ILedUpdateFunction updateFunction)
            {
                if(updateFunction is null)
                {
                    throw new ArgumentNullException(nameof(updateFunction));
                }
                _updateFunction = updateFunction;
            }
        }
        class LedCommonUpdateFunction: ILedUpdateFunction
        {
            public Color Current
            {
                get
                {
                    return _currentColor;
                }
            }
            Color _defaultColor = Color.white;
            Color _targetColor = Color.white;

            Color _currentColor = Color.white;

            float _durationMs = 0f;
            float _elapsedMs = 0f;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Update(float deltaMs)
            {
                if (_elapsedMs >= _durationMs)
                {
                    _currentColor = _defaultColor;
                    return;
                }
                _elapsedMs += deltaMs;
                _currentColor = _targetColor;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Reset()
            {
                _elapsedMs = 0f;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void SetColor(Color newColor)
            {
                _defaultColor = newColor;
            }
            /// <summary>Ends a timed color and shows one color from now on, also before the next update.</summary>
            /// <param name="color">The color shown.</param>
            public void Restart(Color color)
            {
                _defaultColor = color;
                _targetColor = color;
                _currentColor = color;
                _durationMs = 0f;
                _elapsedMs = 0f;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void SetColor(Color newColor, long durationMs)
            {
                SetColor(newColor, TimeSpan.FromMilliseconds(durationMs));
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void SetColor(Color newColor, TimeSpan duration)
            {
                _targetColor = newColor;
                _durationMs = (float)duration.TotalMilliseconds;
                _elapsedMs = 0f;
            }
        }
        class LedLinearUpdateFunction : ILedUpdateFunction
        {
            public Color Current
            {
                get
                {
                    return _currentColor;
                }
            }
            Color _from = Color.white;
            Color _to = Color.white;

            Color _currentColor = Color.white;

            float _durationMs = 0f;
            float _elapsedMs = 0f;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Update(float deltaMs)
            {
                if (_elapsedMs >= _durationMs)
                {
                    _currentColor = _to;
                    return;
                }
                var t = _elapsedMs / _durationMs;
                _currentColor = Color.Lerp(_from, _to, t);
                _elapsedMs += deltaMs;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Reset()
            {
                _elapsedMs = 0f;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void LinearTo(Color from, Color to, long durationMs)
            {
                LinearTo(from, to, TimeSpan.FromMilliseconds(durationMs));
            }
            /// <summary>Ends a fade and shows one color from now on, also before the next update.</summary>
            /// <param name="color">The color shown.</param>
            public void Restart(Color color)
            {
                _from = color;
                _to = color;
                _currentColor = color;
                _durationMs = 0f;
                _elapsedMs = 0f;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void LinearTo(Color from, Color to, TimeSpan duration)
            {
                _from = from;
                _to = to;
                _durationMs = (float)duration.TotalMilliseconds;
                _elapsedMs = 0f;
            }
        }
        class LedSineUpdateFunction : ILedUpdateFunction
        {
            public Color Current
            {
                get
                {
                    return _currentColor;
                }
            }
            Color _defaultColor = Color.white;
            Color _currentColor = Color.white;

            float _T_Ms = 0f;
            float _elapsedMs = 0f;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Update(float deltaMs)
            {
                if (_elapsedMs >= _T_Ms)
                {
                    _elapsedMs = _elapsedMs % _T_Ms;
                }
                var a = Mathf.Abs(Mathf.Sin((_elapsedMs / _T_Ms) * Mathf.PI));
                _currentColor = Color.Lerp(Color.black, _defaultColor, a);
                _elapsedMs += deltaMs;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Reset()
            {
                _elapsedMs = 0f;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void SetSineFunc(Color color, long T_Ms, float phi = 0.5f)
            {
                SetSineFunc(color, TimeSpan.FromMilliseconds(T_Ms), phi);
            }
            /// <summary>
            /// Restarts the wave from its start with a new peak color, which is also shown until the next update; the
            /// period stays until the next <see cref="SetSineFunc(Color, TimeSpan, float)"/>.
            /// </summary>
            /// <param name="color">The peak color.</param>
            public void Restart(Color color)
            {
                _defaultColor = color;
                _currentColor = color;
                _elapsedMs = 0f;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void SetSineFunc(Color color, TimeSpan T, float phi = 0.5f)
            {
                if(phi > 1f || phi < 0f)
                {
                    throw new ArgumentOutOfRangeException(nameof(phi), "phi must be in [0, 1]");
                }
                if(T.TotalMilliseconds <= 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(T), "T must be greater than 0");
                }
                _defaultColor = color;
                _T_Ms = (float)T.TotalMilliseconds;
                _elapsedMs = _T_Ms * phi;
            }
        }
    }
}
