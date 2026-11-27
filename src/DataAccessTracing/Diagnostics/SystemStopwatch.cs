using System.Diagnostics;

namespace DataAccessTracing.Diagnostics
{
    internal sealed class SystemStopwatch : IStopwatch
    {
        private readonly Stopwatch _sw = new();
        public TimeSpan Elapsed => _sw.Elapsed;
        public void Start() => _sw.Start();
        public void Stop() => _sw.Stop();
        public void Reset() => _sw.Reset();

        private SystemStopwatch() { }
        public static Func<IStopwatch> Factory { get; } = () => new SystemStopwatch();
    }
}
