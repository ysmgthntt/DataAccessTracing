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

        internal int Threshold => threshold;

        // 通知が必要な場合は true を返す。通知はロックの外で行う。
        internal bool Increment(out int count)
        {
            lock (_lock)
            {
                count = ++_count;
                if (count < threshold || _notified)
                    return false;
                _notified = true;
                return true;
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
