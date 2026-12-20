#if UNPARAMETERIZED_QUERY_DETECTION
namespace DataAccessTracing.Monitoring
{
    // コマンドの形ごとに最初に実行したときのリテラルの値を覚え、同じ形が別の値で実行されたかを判定する (パラメーターを使わずに値を埋め込んだ SQL の検出)。
    // トレース用のファクトリーやデータソースごとに作成し、そのコマンド間で共有する。並列に実行されるコマンドから呼ばれるため、ロックで同期する。
    internal sealed class LiteralVariationTracker
    {
        // メモリ使用量の上限。覚えた形の数がこれに達したら新しい形は追加しない (覚えている形の判定は続ける)。
        internal const int Capacity = 10_000;

        private readonly object _lock = new();

        // 形ごとに最初に見たリテラルの値。報告済みの形は null にする (以降は判定せず、値も保持しない)。
        // 形では、リテラルを置き換えた ? と位置指定パラメーターの ? や、リテラルとパラメーターの IN リストを区別しない。
        // そのため、 A = 1 AND B = ? と A = ? AND B = 2 や、 IN (1, 2) と IN (@p1, @p2) のように別々のコードの形が一致すると、
        // それぞれのコードの値が変わらなくても通知し、その形は以降報告しないことがある。
        // 同じコードはリテラルとパラメーターを毎回同じ位置に出し、別々のコードの形が一致することはまれなため、位置を区別する形を別に作らず許容する。
        private readonly Dictionary<string, string[]?> _literalsByShape = new(StringComparer.Ordinal);

        // 形を初めて見たときは値を覚える。覚えた値と異なる値 (個数の違いを含む) のときに true を返し、その形は以降報告しない。通知はロックの外で行う。
        internal bool TryReport(string shapeText, string[] literals)
        {
            lock (_lock)
            {
                if (!_literalsByShape.TryGetValue(shapeText, out var firstLiterals))
                {
                    if (_literalsByShape.Count < Capacity)
                        _literalsByShape.Add(shapeText, literals);
                    return false;
                }
                if (firstLiterals is null || firstLiterals.SequenceEqual(literals, StringComparer.Ordinal))
                    return false;
                _literalsByShape[shapeText] = null;
                return true;
            }
        }
    }
}
#endif
