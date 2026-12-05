namespace DataAccessTracing.Diagnostics
{
    // 接続が Open されてから閾値を超えても Close されない場合に通知する。 Open ごとに作成する。
    // TracingConnection を参照しないため、タイマーの待機中も TracingConnection の回収 (Dispose 漏れの検出) を妨げない。
    internal sealed class OpenConnectionWatch
    {
        private readonly DataAccessTraceHandler _traceHandler;
        private readonly ConnectionInfo _info;
        private readonly object _lock = new();
        private IDisposable? _timer;
        private bool _stopped;

        private OpenConnectionWatch(DataAccessTraceHandler traceHandler, ConnectionInfo info)
        {
            _traceHandler = traceHandler;
            _info = info;
        }

        internal static OpenConnectionWatch Start(DataAccessTraceHandler traceHandler, ConnectionInfo info, TimeSpan threshold, ITimerScheduler scheduler)
        {
            var watch = new OpenConnectionWatch(traceHandler, info);
            var timer = scheduler.Schedule(threshold, watch.OnElapsed);
            bool stopped;
            lock (watch._lock)
            {
                stopped = watch._stopped;
                if (!stopped)
                    watch._timer = timer;
            }
            if (stopped)
                timer.Dispose();
            return watch;
        }

        internal void Stop() => TryStop();

        private bool TryStop()
        {
            IDisposable? timer;
            lock (_lock)
            {
                if (_stopped)
                    return false;
                _stopped = true;
                timer = _timer;
                _timer = null;
            }
            timer?.Dispose();
            return true;
        }

        private void OnElapsed()
        {
            // Close と同時に発生した場合は、先に Stop された方を優先する。
            if (!TryStop())
                return;

            // タイマーのスレッドで例外が発生するとプロセスが終了するため、ハンドラーで発生した例外は無視する。
            try
            {
                _traceHandler.OnLongOpenConnectionDetected(_info);
            }
            catch { }
        }
    }
}
