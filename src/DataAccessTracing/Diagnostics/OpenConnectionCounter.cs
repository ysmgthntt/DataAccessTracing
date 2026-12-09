namespace DataAccessTracing.Diagnostics
{
    // 同時に開いている接続数を数え、閾値に達したかを判定する。トレース用のファクトリーやデータソースごとに作成し、その接続間で共有する。
    // 閾値付近で増減を繰り返すたびに通知しないよう、通知後は接続数が閾値の半分以下に減るまで次の通知を行わない。
    // 接続数と通知状態は一体で判定する必要があるため、ロックで同期する。
    internal sealed class OpenConnectionCounter(int threshold)
    {
        private readonly object _lock = new();
        private int _count;
        private bool _notified;
        // 通知済みにするたびに増やし、取り消す対象の通知を識別する。
        private int _generation;

        // 通知が必要な場合は true を返す。通知はロックの外で行う。
        internal bool Increment(out int count, out int generation)
        {
            lock (_lock)
            {
                count = ++_count;
                generation = _generation;
                if (count < threshold || _notified)
                    return false;
                _notified = true;
                generation = ++_generation;
                return true;
            }
        }

        // Increment が true を返した後、通知する前に例外が発生した場合に呼び、次に閾値以上で数えたときに通知されるようにする。
        // 通知待ちの間に半分以下に減ってから別の接続で通知済みになっている場合は、その通知済みを解除しないよう、同じ世代の場合だけ取り消す。
        internal void CancelNotification(int generation)
        {
            lock (_lock)
            {
                if (_notified && _generation == generation)
                    _notified = false;
            }
        }

        internal void Decrement()
        {
            lock (_lock)
            {
                if (--_count <= threshold / 2)
                    _notified = false;
            }
        }
    }
}
