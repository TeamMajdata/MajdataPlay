using System;
#nullable enable
namespace MajdataPlay.Timer
{
    /// <summary>Advances the gameplay clock at a rate locked to the position that is currently being heard.</summary>
    /// <remarks>
    /// The clock is a monotonic integral of its rate, so changing the rate never moves the time backwards or jumps it. A
    /// trusted startup error can use a temporary rate while audio samples are available. Ordinary locking combines a
    /// frequency estimate over a sliding window with a small phase correction.
    /// </remarks>
    internal sealed class AudioLockedGameClock
    {
        /// <summary>Limits how far the rate may deviate from one.</summary>
        private const double MaxRateDeviation = 0.005;
        /// <summary>Limits the frequency estimate taken from the regression window.</summary>
        private const double SlopeLimit = 0.002;
        /// <summary>Limits the phase correction while the clock is acquiring the audio position.</summary>
        private const double AcquireTrimLimit = 0.002;
        /// <summary>Limits the phase correction once the clock is close to the audio position.</summary>
        private const double LockedTrimLimit = 0.0002;
        /// <summary>Limits the time constant used to filter the phase error.</summary>
        private const double ErrorFilterSeconds = 0.2;
        /// <summary>Sets how often a regression sample is taken.</summary>
        private const double SampleIntervalSeconds = 0.1;
        /// <summary>Sets how much history the regression uses.</summary>
        private const double WindowSeconds = 4;
        /// <summary>Sets the capacity of the regression history.</summary>
        private const int MaxSamples = 64;
        /// <summary>Sets how fast the rate may change per second.</summary>
        private const double RateSlewPerSecond = 0.003;
        /// <summary>Limits the temporary rate used to catch up an initial phase error.</summary>
        private const double MaxCatchUpDeviation = 0.05;
        /// <summary>Sets the initial phase error at or below which no temporary catch-up rate is used.</summary>
        private const double MinInitialCatchUpPhaseSeconds = 0.0002;
        /// <summary>Defines the exclusive limit for trusting an initial phase error as output latency.</summary>
        private const double MaxInitialCatchUpPhaseSeconds = 0.25;
        /// <summary>Sets the tolerated difference between actual and expected audio advancement.</summary>
        private const double ReferenceDiscontinuitySeconds = 1.0;
        /// <summary>Sets the phase error below which the clock is considered locked.</summary>
        private const double LockThresholdSeconds = 0.003;
        /// <summary>Sets the phase error the clock must stay below before the chart may start.</summary>
        private const double StartConvergenceSeconds = 0.003;
        /// <summary>Sets the proportional gain used while the silent pre-roll is settling.</summary>
        private const double PreRollGain = 2.0;
        /// <summary>Limits the phase correction while the silent pre-roll is settling.</summary>
        private const double PreRollTrimLimit = 0.1;
        /// <summary>Limits how far the rate may deviate while the silent pre-roll is settling.</summary>
        private const double PreRollMaxDeviation = 0.1;
        /// <summary>Sets how fast the rate may change while the silent pre-roll is settling.</summary>
        private const double PreRollSlewPerSecond = 0.5;

        /// <summary>Sets how long to wait for the first advancing audio position after starting the stream.</summary>
        private const double PlaybackStartTimeoutSeconds = 0.5;
        /// <summary>Allows for sampling jitter when validating the first position after a seek.</summary>
        private const double PlaybackStartToleranceSeconds = 0.025;

        readonly double[] _sampleWall = new double[MaxSamples];
        readonly double[] _sampleHeard = new double[MaxSamples];
        int _sampleCount;
        int _sampleHead;

        double _gameTime;
        double _rate = 1;
        double _lastWall;
        double _phaseError;
        double _filteredError;
        double _integral;
        double _lastHeard;
        double? _lastReferenceWall;
        double _sampleElapsed;
        double _estimatedSlope = 1;
        double _catchUpRemaining;
        bool _hadReferenceOnLastTick;
        bool _initialized;
        bool _preRollAcquisition;

        /// <summary>Enables the fast phase correction used while the silent pre-roll is settling.</summary>
        /// <param name="enabled">Whether the clock may use the larger gain and rate limits.</param>
        internal void SetPreRollAcquisition(bool enabled)
        {
            if (_preRollAcquisition && !enabled)
            {
                // Leaving the fast mode: keep the rate inside the normal band so the chart does not start far fast.
                _rate = Clamp(_rate, 1 - MaxRateDeviation, 1 + MaxRateDeviation);
            }
            _preRollAcquisition = enabled;
        }

        /// <summary>Gets a value indicating whether <see cref="Reset"/> has supplied a starting position.</summary>
        internal bool IsInitialized => _initialized;

        /// <summary>Gets the current game time in seconds.</summary>
        internal double GameTime => _gameTime;

        /// <summary>Gets the current clock rate, where one means the system clock rate.</summary>
        internal double Rate => _rate;

        /// <summary>Gets the phase error between the heard audio position and the game time in seconds.</summary>
        internal double PhaseError => _phaseError;

        /// <summary>Gets the filtered phase error used to select the correction limit, in seconds.</summary>
        internal double FilteredError => _filteredError;

        /// <summary>
        /// Gets a value indicating whether the clock has locked to the audio position and its error is below the start
        /// gate: both the instantaneous and the filtered phase error must be under three milliseconds.
        /// </summary>
        internal bool IsConverged =>
            _initialized &&
            _catchUpRemaining <= 0 &&
            Math.Abs(_phaseError) < StartConvergenceSeconds &&
            Math.Abs(_filteredError) < StartConvergenceSeconds;

        /// <summary>
        /// Moves the clock and the audio reference it compares against by the same amount, so a seek of the played stream
        /// keeps the current phase instead of making the clock settle again.
        /// </summary>
        /// <param name="deltaSeconds">The position change caused by the seek.</param>
        internal void Rebase(double deltaSeconds)
        {
            if (!_initialized || deltaSeconds == 0)
            {
                return;
            }

            _gameTime += deltaSeconds;
            _lastHeard += deltaSeconds;
            // The regression window measured the old position, so start a new one instead of mixing both.
            _sampleCount = 0;
            _sampleHead = 0;
            _sampleElapsed = 0;
        }

        /// <summary>Gets the number of regression samples currently retained.</summary>
        internal int SampleCount => _sampleCount;

        /// <summary>Gets the last frequency estimate made from the regression window.</summary>
        internal double EstimatedSlope => _estimatedSlope;

        /// <summary>Drops the current state so the next <see cref="Tick"/> starts a new acquisition.</summary>
        internal void Clear()
        {
            _gameTime = 0;
            _rate = 1;
            _lastWall = 0;
            _phaseError = 0;
            _filteredError = 0;
            _integral = 0;
            _lastHeard = 0;
            _lastReferenceWall = null;
            _sampleElapsed = 0;
            _estimatedSlope = 1;
            _catchUpRemaining = 0;
            _hadReferenceOnLastTick = false;
            _preRollAcquisition = false;
            _sampleCount = 0;
            _sampleHead = 0;
            _initialized = false;
        }

        /// <summary>Starts the clock at a known game and audio position.</summary>
        /// <param name="wallSeconds">The current system time in seconds.</param>
        /// <param name="gameSeconds">The game time at <paramref name="wallSeconds"/>.</param>
        /// <param name="heardSeconds">The audio position that is currently being heard, in output seconds.</param>
        /// <param name="catchUpSeconds">
        /// The minimum duration of a temporary correction for a trusted initial phase error. Zero disables it.
        /// </param>
        internal void Reset(double wallSeconds, double gameSeconds, double heardSeconds, double catchUpSeconds = 0)
        {
            _gameTime = gameSeconds;
            _lastWall = wallSeconds;
            _phaseError = heardSeconds - gameSeconds;
            _filteredError = _phaseError;
            _integral = 0;
            _lastHeard = heardSeconds;
            _lastReferenceWall = wallSeconds;
            _hadReferenceOnLastTick = true;
            _sampleElapsed = 0;
            _estimatedSlope = 1;
            StartCatchUp(catchUpSeconds);
            _sampleCount = 0;
            _sampleHead = 0;
            _initialized = true;
        }

        /// <summary>Advances the shared clock while a virtual pre-roll or engine stream supplies its reference.</summary>
        /// <param name="elapsedSeconds">Unscaled wall time at the input sample.</param>
        /// <param name="fallbackTime">The current chart time before the output device has a reference.</param>
        /// <param name="reference">The audible chart position or null while unavailable.</param>
        /// <param name="hasPreRoll">Whether silent samples precede the music.</param>
        /// <param name="previousSeconds">The previous frame's chart position.</param>
        /// <returns>The continuous chart time in seconds.</returns>
        internal double TickFromReference(double elapsedSeconds, float fallbackTime, double? reference,
                                          bool hasPreRoll, float previousSeconds)
        {
            if (reference is double heardOutputSeconds)
            {
                if (!IsInitialized)
                {
                    if (hasPreRoll && Math.Abs(heardOutputSeconds - fallbackTime) < 0.5f)
                    {
                        // Nothing is playing yet, so the silent pre-roll can absorb the initial offset by
                        // running the rate a little faster instead of stepping the time.
                        Reset(elapsedSeconds, fallbackTime, heardOutputSeconds, 0);
                    }
                    else
                    {
                        // Keep the wall-clock value so the clock never steps backwards. The first
                        // audible position can be behind it by the output latency. A short temporary
                        // rate removes that phase error continuously.
                        Reset(elapsedSeconds, fallbackTime, heardOutputSeconds, 2.0);
                    }
                }

                // While the chart has not started, a stronger rate change removes any offset quickly. The
                // pre-roll is silent, so the faster rate is inaudible and the chart starts settled.
                SetPreRollAcquisition(hasPreRoll && previousSeconds < 0f);
                return Tick(elapsedSeconds, heardOutputSeconds, true);
            }
            else if (IsInitialized)
            {
                return Tick(elapsedSeconds, 0, false);
            }
            else
            {
                return fallbackTime;
            }
        }

        /// <summary>Advances the chart through a non-pre-roll start and locks to the first advancing audio position.</summary>
        /// <param name="wallSeconds">The current timeline time.</param>
        /// <param name="fallbackSeconds">The chart time of the wall-clock lead-in.</param>
        /// <param name="playbackStartSeconds">The chart position at which audio was started.</param>
        /// <param name="playbackStartedAt">The timeline time of the play request, or null during the lead-in.</param>
        /// <param name="heardSeconds">The currently heard chart position, if available.</param>
        /// <returns>The game time for the current frame.</returns>
        internal double TickFromPlaybackStart(double wallSeconds, double fallbackSeconds, double playbackStartSeconds,
                                             double? playbackStartedAt, double? heardSeconds)
        {
            if (_initialized)
            {
                return Tick(wallSeconds, heardSeconds.GetValueOrDefault(), heardSeconds.HasValue);
            }

            if (playbackStartedAt is double startWall)
            {
                var elapsed = wallSeconds - startWall;
                if (heardSeconds is double heard && heard > playbackStartSeconds &&
                    heard <= playbackStartSeconds + elapsed + PlaybackStartToleranceSeconds)
                {
                    Reset(wallSeconds, heard, heard);
                    return _gameTime;
                }
                if (elapsed >= PlaybackStartTimeoutSeconds)
                {
                    Reset(wallSeconds, playbackStartSeconds, playbackStartSeconds);
                    _lastReferenceWall = null;
                    _hadReferenceOnLastTick = false;
                    return _gameTime;
                }
            }

            return Math.Min(fallbackSeconds, playbackStartSeconds);
        }

        /// <summary>Advances the clock to a system time and follows the heard audio position.</summary>
        /// <param name="wallSeconds">The current system time in seconds.</param>
        /// <param name="heardSeconds">The audio position that is currently being heard, in output seconds.</param>
        /// <param name="hasReference">Whether <paramref name="heardSeconds"/> is a valid reference.</param>
        /// <returns>The game time for the current frame.</returns>
        internal double Tick(double wallSeconds, double heardSeconds, bool hasReference)
        {
            if (!_initialized)
            {
                Reset(wallSeconds, 0, hasReference ? heardSeconds : 0);
                if (!hasReference)
                {
                    _lastReferenceWall = null;
                    _hadReferenceOnLastTick = false;
                }
                return _gameTime;
            }

            var deltaTime = wallSeconds - _lastWall;
            if (deltaTime < 0)
            {
                // The wall clock jumped backwards; keep the game time but restart the measurement.
                _lastWall = wallSeconds;
                return _gameTime;
            }

            var hadReference = _hadReferenceOnLastTick;
            var referenceJumped = hasReference && _lastReferenceWall is double referenceWall &&
                Math.Abs(heardSeconds - _lastHeard - Math.Max(0, wallSeconds - referenceWall) * _estimatedSlope) >
                ReferenceDiscontinuitySeconds;
            _lastWall = wallSeconds;
            _hadReferenceOnLastTick = hasReference;

            var catchUpDelta = 0.0;
            if (_catchUpRemaining > 0)
            {
                // Apply the temporary rate only across a verified interval and stop it at its exact deadline.
                var canCatchUp = hasReference && hadReference && !referenceJumped;
                catchUpDelta = canCatchUp ? Math.Min(deltaTime, _catchUpRemaining) : 0;
                _catchUpRemaining -= catchUpDelta;
                _gameTime += deltaTime + catchUpDelta * (_rate - 1);
                if (!canCatchUp || _catchUpRemaining == 0)
                {
                    _rate = 1;
                }
            }
            else
            {
                _gameTime += deltaTime * _rate;
            }

            if (!hasReference)
            {
                _rate = MoveTowards(_rate, 1, RateSlewPerSecond * deltaTime);
                return _gameTime;
            }

            // A seek or a backend restart changes the reference beyond its expected advance.
            if (referenceJumped)
            {
                Reset(wallSeconds, _gameTime, heardSeconds);
                return _gameTime;
            }

            _lastHeard = heardSeconds;
            _lastReferenceWall = wallSeconds;
            _phaseError = heardSeconds - _gameTime;
            var filter = 1 - Math.Exp(-deltaTime / ErrorFilterSeconds);
            _filteredError += (_phaseError - _filteredError) * filter;

            // Accumulate time since the last sample rather than looking at one frame interval: at 60 FPS a frame is
            // only about 16 ms, so a direct deltaTime comparison would never take a sample.
            _sampleElapsed += deltaTime;
            if (_sampleElapsed >= SampleIntervalSeconds)
            {
                AddSample(wallSeconds, heardSeconds);
                _sampleElapsed %= SampleIntervalSeconds;
            }

            var slope = EstimateSlope(wallSeconds);
            _estimatedSlope = slope;

            if (!hadReference && _catchUpRemaining > 0)
            {
                StartCatchUp(_catchUpRemaining);
            }
            if (_catchUpRemaining > 0)
            {
                return _gameTime;
            }

            var trimDelta = deltaTime - catchUpDelta;
            var trimLimit = PreRollTrimLimit;
            if (!_preRollAcquisition)
            {
                var acquiring = Math.Abs(_filteredError) > LockThresholdSeconds;
                trimLimit = acquiring ? AcquireTrimLimit : LockedTrimLimit;
            }
            var gain = _preRollAcquisition ? PreRollGain : 0.25;
            _integral += _filteredError * trimDelta * 0.05;
            _integral = Clamp(_integral, -trimLimit, trimLimit);
            var trim = Clamp(gain * _filteredError + _integral, -trimLimit, trimLimit);
            var maxDeviation = _preRollAcquisition ? PreRollMaxDeviation : MaxRateDeviation;
            var slew = _preRollAcquisition ? PreRollSlewPerSecond : RateSlewPerSecond;
            var target = Clamp(slope + trim, 1 - maxDeviation, 1 + maxDeviation);
            _rate = MoveTowards(_rate, target, slew * trimDelta);

            return _gameTime;
        }

        /// <summary>Chooses a temporary rate that can fully correct a trusted phase error.</summary>
        /// <param name="minimumSeconds">The minimum available correction time, or zero to skip it.</param>
        void StartCatchUp(double minimumSeconds)
        {
            var absoluteError = Math.Abs(_phaseError);
            if (minimumSeconds > 0 && absoluteError > MinInitialCatchUpPhaseSeconds && absoluteError < MaxInitialCatchUpPhaseSeconds)
            {
                _catchUpRemaining = Math.Max(minimumSeconds, absoluteError / MaxCatchUpDeviation);
                _rate = 1 + _phaseError / _catchUpRemaining;
            }
            else
            {
                _catchUpRemaining = 0;
                _rate = 1;
            }
        }

        void AddSample(double wallSeconds, double heardSeconds)
        {
            var index = (_sampleHead + _sampleCount) % MaxSamples;
            if (_sampleCount < MaxSamples)
            {
                index = (_sampleHead + _sampleCount) % MaxSamples;
                _sampleCount++;
            }
            else
            {
                index = _sampleHead;
                _sampleHead = (_sampleHead + 1) % MaxSamples;
            }

            _sampleWall[index] = wallSeconds;
            _sampleHeard[index] = heardSeconds;
        }

        double EstimateSlope(double wallSeconds)
        {
            if (_sampleCount < 8)
            {
                return 1;
            }

            var cutoff = wallSeconds - WindowSeconds;
            var count = 0;
            var sumWall = 0.0;
            var sumHeard = 0.0;
            var sumWallSquared = 0.0;
            var sumWallHeard = 0.0;
            var oldestWall = double.MaxValue;
            var newestWall = double.MinValue;
            for (var i = 0; i < _sampleCount; i++)
            {
                var index = (_sampleHead + i) % MaxSamples;
                var wall = _sampleWall[index];
                if (wall < cutoff)
                {
                    continue;
                }

                var heard = _sampleHeard[index];
                count++;
                sumWall += wall;
                sumHeard += heard;
                sumWallSquared += wall * wall;
                sumWallHeard += wall * heard;
                oldestWall = Math.Min(oldestWall, wall);
                newestWall = Math.Max(newestWall, wall);
            }

            if (count < 8 || newestWall - oldestWall < 2)
            {
                return 1;
            }

            var denominator = count * sumWallSquared - sumWall * sumWall;
            if (Math.Abs(denominator) < 1e-9)
            {
                return 1;
            }

            var slope = (count * sumWallHeard - sumWall * sumHeard) / denominator;
            return Clamp(slope, 1 - SlopeLimit, 1 + SlopeLimit);
        }

        static double MoveTowards(double current, double target, double maxDelta)
        {
            if (maxDelta <= 0)
            {
                return current;
            }

            var delta = target - current;
            if (delta > maxDelta)
            {
                return current + maxDelta;
            }
            if (delta < -maxDelta)
            {
                return current - maxDelta;
            }

            return target;
        }

        static double Clamp(double value, double minimum, double maximum)
        {
            if (value < minimum)
            {
                return minimum;
            }
            if (value > maximum)
            {
                return maximum;
            }

            return value;
        }
    }
}
