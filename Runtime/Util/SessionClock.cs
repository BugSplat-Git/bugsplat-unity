using System;
using System.Diagnostics;
using BugSplatUnity.Runtime.Replay;

namespace BugSplatUnity.Runtime.Util
{
    // Breadcrumb times and replay frame times both come from here, so viewers can line them up. The wall
    // clock is read once, so changing it mid-session cannot reorder anything.
    internal static class SessionClock
    {
        private static readonly long startTimestamp = Stopwatch.GetTimestamp();
        private static readonly long startUs = Bsr1.ToUnixMicroseconds(DateTime.UtcNow);
        private static readonly double microsecondsPerTick = 1_000_000.0 / Stopwatch.Frequency;

        public static long StartUs => startUs;

        public static Guid SessionId { get; } = Guid.NewGuid();

        public static long NowUs()
        {
            return startUs + (long)((Stopwatch.GetTimestamp() - startTimestamp) * microsecondsPerTick);
        }
    }
}
