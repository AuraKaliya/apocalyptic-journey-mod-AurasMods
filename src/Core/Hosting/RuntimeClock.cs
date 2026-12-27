using System;
using System.Diagnostics;

namespace Aura.Core;

// Local polling and timers only. Never serialize these values, send them to
// a peer or compare them to UTC deadlines stored by the game.
internal static class RuntimeClock
{
    private static readonly Stopwatch uptime=Stopwatch.StartNew();
    internal static TimeSpan Elapsed=>uptime.Elapsed;
    internal static TimeSpan AfterSeconds(double seconds)=>Elapsed+TimeSpan.FromSeconds(seconds);
    internal static TimeSpan AfterMilliseconds(double milliseconds)=>Elapsed+TimeSpan.FromMilliseconds(milliseconds);
}
