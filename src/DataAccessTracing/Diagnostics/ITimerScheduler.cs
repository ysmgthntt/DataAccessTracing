namespace DataAccessTracing.Diagnostics
{
    internal interface ITimerScheduler
    {
        // dueTime 経過後に callback を 1 回だけ呼び出す。戻り値を Dispose すると取り消す。
        IDisposable Schedule(TimeSpan dueTime, Action callback);
    }

    internal sealed class SystemTimerScheduler : ITimerScheduler
    {
        public static SystemTimerScheduler Instance { get; } = new();

        private SystemTimerScheduler() { }

        public IDisposable Schedule(TimeSpan dueTime, Action callback)
            => new Timer(static state => ((Action)state!)(), callback, (long)dueTime.TotalMilliseconds, Timeout.Infinite);
    }
}
