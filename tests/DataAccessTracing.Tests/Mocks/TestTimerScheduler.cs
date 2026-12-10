using DataAccessTracing.Monitoring;

namespace DataAccessTracing.Tests.Mocks
{
    internal sealed class TestTimerScheduler : ITimerScheduler
    {
        private readonly List<ScheduledTimer> _timers = new();

        public IList<ScheduledTimer> Timers => _timers;

        // true の場合、 Schedule から戻る前に発火させる。タイマーが登録の直後に発生した場合を再現する。
        public bool FiresOnSchedule { get; set; }

        public IDisposable Schedule(TimeSpan dueTime, Action callback)
        {
            var timer = new ScheduledTimer(dueTime, callback);
            _timers.Add(timer);
            if (FiresOnSchedule)
                timer.Fire();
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
