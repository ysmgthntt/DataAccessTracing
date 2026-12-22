using System.Diagnostics;

namespace DataAccessTracing.Monitoring
{
    internal sealed class SystemStopwatch : Stopwatch, IStopwatch
    {
        private SystemStopwatch() { }
        public static Func<IStopwatch> Factory { get; } = () => new SystemStopwatch();
    }
}
