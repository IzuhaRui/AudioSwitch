using System;

namespace AudioSwitch.Audio
{
    /// <summary>Exponential delay used after an endpoint COM call fails.</summary>
    internal static class EndpointRetryPolicy
    {
        internal const int BaseDelayMilliseconds = 1000;
        internal const int MaximumDelayMilliseconds = 30000;

        internal static int DelayMilliseconds(int failuresBefore)
        {
            int exponent = Math.Max(0, Math.Min(failuresBefore, 5));
            return Math.Min(MaximumDelayMilliseconds,
                BaseDelayMilliseconds * (1 << exponent));
        }
    }

    /// <summary>Adaptive meter cadence: fast while audio is active, slow while silent.</summary>
    internal sealed class MeterPollingPolicy
    {
        internal const double FastIntervalSeconds = 0.1;
        internal const double IdleIntervalSeconds = 0.4;
        internal const double KeepHotSeconds = 1.5;
        internal const float SignalThreshold = 0.005f;

        private long _hotUntilTimestamp;

        internal double RegisterSample(float peak, long now)
        {
            if (peak >= SignalThreshold)
            {
                _hotUntilTimestamp = now + SecondsToTicks(KeepHotSeconds);
                return FastIntervalSeconds;
            }

            return now < _hotUntilTimestamp ? FastIntervalSeconds : IdleIntervalSeconds;
        }

        internal static long SecondsToTicks(double seconds)
        {
            return (long)(seconds * System.Diagnostics.Stopwatch.Frequency);
        }
    }
}
