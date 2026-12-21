#if UNPARAMETERIZED_QUERY_DETECTION
using System.Security.Cryptography;
using System.Text;

namespace DataAccessTracing.Monitoring
{
    // コマンドの形ごとに最初に実行したときのリテラルの値を覚え、同じ形が別の値で実行されたかを判定する (パラメーターを使わずに値を埋め込んだ SQL の検出)。
    // トレース用のファクトリーやデータソースごとに作成し、そのコマンド間で共有する。並列に実行されるコマンドから呼ばれるため、ロックで同期する。
    internal sealed class LiteralVariationTracker
    {
        // メモリ使用量の上限。覚えた形の数がこれに達したら新しい形は追加しない (覚えている形の判定は続ける)。
        // IsUnparameterizedQueryDetectionEnabled のドキュメントコメントにこの値を書いているため、変えるときは合わせて直す。
        internal const int Capacity = 10_000;

        private readonly object _lock = new();

        // 形のキーごとに、最初に見たリテラルの値のキー。報告済みの形は null にする (以降は判定しない)。
        // 形では、リテラルを置き換えた ? と位置指定パラメーターの ? や、リテラルとパラメーターの IN リストを区別しない。
        // そのため、 A = 1 AND B = ? と A = ? AND B = 2 や、 IN (1, 2) AND Active = 1 と IN (@p1, @p2) AND Active = 1 のように別々のコードの形が一致すると、
        // それぞれのコードの値が変わらなくても通知し、その形は以降報告しないことがある。
        // 同じコードはリテラルとパラメーターを毎回同じ位置に出し、別々のコードの形が一致することはまれなため、位置を区別する形を別に作らず許容する。
        private readonly Dictionary<long, long?> _literalsKeyByShapeKey = new();

        // 形を初めて見たときは値のキーを覚える。覚えたキーと異なる値 (個数の違いを含む) のときに true を返し、その形は以降報告しない。通知はロックの外で行う。
        // 値のキーは、数えない形 (上限を超えた新しい形) と報告済みの形では作らない。
        internal bool TryReport(string shapeText, string[] literals)
        {
            // 形のキーはどの実行でも必要で、ほかの状態によらず決まるため、ロックの外で作る。
            long shapeKey = Hash(shapeText);
            lock (_lock)
            {
                // 覚えている形は報告済みなら、まだない形は上限に達していれば、値のキーを作らずに終える。
                if (_literalsKeyByShapeKey.TryGetValue(shapeKey, out long? firstKey) ? firstKey is null : _literalsKeyByShapeKey.Count >= Capacity)
                    return false;
            }

            // 値のキーは固定のリテラルを持つ形でも毎回作るため、ファクトリーなどの全コマンドで共有するロックを長く持たないよう、ロックの外で作る。
            // リテラルは「長さ:値」の形で並べてからハッシュにする (N+1 問題の検出の値のキーと同じ方法)。
            var sb = new StringBuilder();
            foreach (string literal in literals)
                sb.Append(literal.Length).Append(':').Append(literal);
            long literalsKey = Hash(sb.ToString());

            // キーを作っている間に、ほかの実行で形を覚えたり報告済みになったり上限に達したりしていることがあるため、改めて確認する。
            lock (_lock)
            {
                if (!_literalsKeyByShapeKey.TryGetValue(shapeKey, out long? firstKey))
                {
                    if (_literalsKeyByShapeKey.Count < Capacity)
                        _literalsKeyByShapeKey.Add(shapeKey, literalsKey);
                    return false;
                }
                if (firstKey is null || firstKey == literalsKey)
                    return false;
                _literalsKeyByShapeKey[shapeKey] = null;
                return true;
            }

            // 形を覚えている間ずっと持ち続けるため、長い形や多数のリテラルでもメモリが増えず、埋め込まれた値が平文で残らないよう、 SHA-256 の先頭 8 バイトにする。
            // 値のキーが衝突すると値の違いを見逃し、形のキーが衝突すると別の形の値と比べて誤って通知することがあるが、どちらもまれなため許容する。
            static long Hash(string text) => BitConverter.ToInt64(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0);
        }
    }
}
#endif
