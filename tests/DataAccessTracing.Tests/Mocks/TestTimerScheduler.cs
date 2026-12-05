using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Tests.Mocks
{
    internal sealed class TestTimerScheduler : ITimerScheduler
    {
        private readonly List<ScheduledTimer> _timers = new();

        public IList<ScheduledTimer> Timers => _timers;

        public IDisposable Schedule(TimeSpan dueTime, Action callback)
        {
            var timer = new ScheduledTimer(dueTime, callback);
            _timers.Add(timer);
            return timer;
        }

        internal sealed class ScheduledTimer(TimeSpan dueTime, Action callback) : IDisposable
        {
            public TimeSpan DueTime => dueTime;

            public bool IsDisposed { get; private set; }

            public void Fire() => callback();

            public void Dispose() => IsDisposed = true;
        }
    }
}
