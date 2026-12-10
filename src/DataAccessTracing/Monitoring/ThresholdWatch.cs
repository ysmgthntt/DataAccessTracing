using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Monitoring
{
    // 開始してから閾値を超えても停止されない場合に、一度だけ通知する。監視の開始ごとに作成する。
    // 通知処理は監視対象 (TracingConnection など) を参照しない static ラムダで受け取るため、
    // タイマーの待機中も監視対象の回収 (Dispose 漏れの検出) を妨げない。
    internal sealed class ThresholdWatch<TInfo> where TInfo : DbObjectInfo
    {
        private readonly DataAccessTraceHandler _traceHandler;
        private readonly TInfo _info;
        private readonly Action<DataAccessTraceHandler, TInfo> _notify;
        private readonly object _lock = new();
        private IDisposable? _timer;
        private bool _stopped;

        private ThresholdWatch(DataAccessTraceHandler traceHandler, TInfo info, Action<DataAccessTraceHandler, TInfo> notify)
        {
            _traceHandler = traceHandler;
            _info = info;
            _notify = notify;
        }

        internal static ThresholdWatch<TInfo> Start(DataAccessTraceHandler traceHandler, TInfo info, Action<DataAccessTraceHandler, TInfo> notify,
            TimeSpan threshold, ITimerScheduler scheduler)
        {
            var watch = new ThresholdWatch<TInfo>(traceHandler, info, notify);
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
            // 停止と同時に発生した場合は、先に停止された方を優先する。
            if (!TryStop())
                return;

            // タイマーのスレッドで例外が発生するとプロセスが終了するため、ハンドラーで発生した例外は無視する。
            try
            {
                _notify(_traceHandler, _info);
            }
            catch { }
        }
    }
}
