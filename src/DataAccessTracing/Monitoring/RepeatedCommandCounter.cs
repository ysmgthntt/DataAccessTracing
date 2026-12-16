namespace DataAccessTracing.Monitoring
{
    // N+1 問題の検出で、形ごとのクエリの実行回数を数える。スコープと、スコープの外では開いている接続ごとに作成する。
    // 同じスコープのクエリは並行して実行されることがある (Task.WhenAll など) ため、ロックで同期する。
    // 回数はカウンターを破棄するまで持ち続ける (スコープの終了時に集計を通知できるようにするため)。
    internal sealed class RepeatedCommandCounter
    {
        // メモリ使用量の上限。数えている形の数がこれに達したら新しい形は追加しない (数えている形は数え続ける)。
        // スコープの外では接続を開いている間ずっと数えるため、長時間開いた接続で形の違うクエリを大量に実行しても増え続けないようにする。
        internal const int Capacity = 10_000;

        private sealed class Entry
        {
            internal int Count { get; set; }
            internal bool IsNotified { get; set; }
        }

        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

        // 回数を加え、通知が必要な場合は true を返す。通知はロックの外で行う。
        // 閾値の異なるコンテキストのクエリを同じスコープで数えても通知が 1 回になるよう、形ごとに通知済みかを持ち、閾値以上で初めて数えたときに通知する。
        // 上限に達して数えられない形は、count を 0 にして false を返す。
        internal bool Increment(string key, int threshold, out int count)
        {
            lock (_entries)
            {
                if (!_entries.TryGetValue(key, out var entry))
                {
                    if (_entries.Count >= Capacity)
                    {
                        count = 0;
                        return false;
                    }
                    _entries.Add(key, entry = new());
                }
                count = ++entry.Count;
                if (entry.IsNotified || count < threshold)
                    return false;
                entry.IsNotified = true;
                return true;
            }
        }
    }
}
