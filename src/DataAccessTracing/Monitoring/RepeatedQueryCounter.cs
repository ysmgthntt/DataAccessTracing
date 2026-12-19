#if REPEATED_QUERY_DETECTION
namespace DataAccessTracing.Monitoring
{
    // N+1 問題の検出で、形ごとのクエリの実行回数を数える。スコープと、スコープの外では開いている接続ごとに作成する。
    // 同じスコープのクエリは並行して実行されることがある (Task.WhenAll など) ため、ロックで同期する。
    // 回数はカウンターを破棄するまで持ち続ける (スコープの終了時に集計を通知できるようにするため)。
    internal sealed class RepeatedQueryCounter
    {
        // メモリ使用量の上限。数えている形の数がこれに達したら新しい形は追加しない (数えている形は数え続ける)。
        // スコープの外では接続を開いている間ずっと数えるため、長時間開いた接続で形の違うクエリを大量に実行しても増え続けないようにする。
        internal const int Capacity = 10_000;

        private sealed class Entry
        {
            internal int Count { get; set; }

            // 通知までに使われた値の組み合わせのキー。通知したら解放し、 null で通知済みを表す。
            // 通知後は記録しないため、値のキーが使うメモリは、おおよそ閾値 × 数えている形の数に収まる。
            internal HashSet<string>? ValueKeys { get; set; } = new(StringComparer.Ordinal);
        }

        private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

        // 回数を加え、通知が必要な場合は true を返す。通知はロックの外で行う。
        // 閾値の異なるコンテキストのクエリを同じスコープで数えても通知が 1 回になるよう、形ごとに通知済みかを持ち、閾値以上で初めて数えたときに通知する。
        // distinctParameterSetCount は通知する場合だけ値の組み合わせの数を設定し、それ以外は 0 にする。
        // 上限に達して数えられない形は、count も 0 にして false を返す。
        internal bool Increment(string key, int threshold, Func<string> getValueKey, out int count, out int distinctParameterSetCount)
        {
            distinctParameterSetCount = 0;

            // 値のキーは書式化の手間がかかるため、数えない形 (上限を超えた新しい形) と通知済みの形では作らない。
            lock (_entries)
            {
                if (!IsCountable(out var entry))
                {
                    count = 0;
                    return false;
                }
                if (entry is { ValueKeys: null })
                {
                    count = ++entry.Count;
                    return false;
                }
            }

            // 値の書式化は利用者のコード (ToString など) を呼ぶことがあるため、ロックの外で作る。
            // ロック中に呼ぶと、そこから同じカウンターを数えた場合に二重に通知したり、別のスレッドを待ってデッドロックしたりする。
            string valueKey = getValueKey();

            // キーを作っている間に、ほかの実行で通知済みになったり上限に達したりしていることがあるため、改めて確認してから数える。
            lock (_entries)
            {
                if (!IsCountable(out var entry))
                {
                    count = 0;
                    return false;
                }
                if (entry is null)
                    _entries.Add(key, entry = new());
                count = ++entry.Count;
                var valueKeys = entry.ValueKeys;
                if (valueKeys is null)
                    return false;
                valueKeys.Add(valueKey);
                if (count < threshold)
                    return false;
                distinctParameterSetCount = valueKeys.Count;
                entry.ValueKeys = null;
                return true;
            }

            // 数えている形は entry を返す。まだない形は、上限に達していなければ entry を null にして true を返す。
            bool IsCountable(out Entry? entry) => _entries.TryGetValue(key, out entry) || _entries.Count < Capacity;
        }

        // 通知前の値のキーを消す。回数と、通知済みかどうか (ValueKeys が null か) は残す。
        internal void ClearValueKeys()
        {
            lock (_entries)
            {
                foreach (var entry in _entries.Values)
                    entry.ValueKeys?.Clear();
            }
        }
    }
}
#endif
