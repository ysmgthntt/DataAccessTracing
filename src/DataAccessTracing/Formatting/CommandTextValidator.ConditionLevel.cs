#if COMMAND_TEXT_VALIDATION
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // 条件の問題の検出で、括弧や CASE の段ごとに持つ状態。
        private struct ConditionLevel(bool isInCondition, bool isSimpleCase = false)
        {
            public bool IsInCondition { get; } = isInCondition;

            // 単純 CASE (CASE expr WHEN ...) の中か。単純 CASE の WHEN は値であり条件ではない。
            public bool IsSimpleCase { get; } = isSimpleCase;

            // BETWEEN の後で、対になる AND をまだ読んでいないか。
            public bool IsInBetween { get; set; }

            public bool HasAnd { get; set; }

            public bool HasOr { get; set; }

            // 条件同士を比べるために読んだ単純な条件。
            public List<NormalizedCondition>? Conditions { get; set; }

            // 段の中の条件同士を比べ、重複、矛盾、 OR で結んだ <> を、この順に返す。
            public readonly IEnumerable<CommandTextIssue> FindProblems()
            {
                // AND と OR が混在する段 (MixedAndOrWithoutParentheses で検出する) と、どちらもない段は対象外とする。
                if (!IsInCondition || Conditions is not { Count: >= 2 } conditions || HasAnd == HasOr)
                    yield break;

                // 違う値と比べる条件を結ぶと問題になる演算子。
                // A = 1 AND A = 2 は決して真にならず、 A <> 1 OR A <> 2 は A が NULL の場合を除いて常に真になる。
                string exclusiveOperator = HasAnd ? "=" : "<>";
                bool duplicate = false;
                bool contradiction = false;
                bool notEqualJoinedByOr = false;
                for (int i = 0; i < conditions.Count; i++)
                {
                    var first = conditions[i];
                    for (int j = i + 1; j < conditions.Count; j++)
                    {
                        var second = conditions[j];
                        if (HasAnd && (ComparesNullReference(first, second) || ComparesNullReference(second, first)))
                        {
                            contradiction = true;
                            continue;
                        }
                        if (first.Left != second.Left)
                            continue;

                        if (first.Right == second.Right && Equals(first.Literal, second.Literal))
                        {
                            duplicate |= first.Operator == second.Operator;
                            contradiction |= HasAnd && Conflicts(first.Operator, second.Operator);
                        }
                        else if (HasAnd && AreDisjointRanges(first, second))
                        {
                            contradiction = true;
                        }
                        else if (first.Operator == exclusiveOperator && second.Operator == exclusiveOperator
                            && AreDifferentLiterals(first.Literal, second.Literal))
                        {
                            contradiction |= HasAnd;
                            notEqualJoinedByOr |= HasOr;
                        }
                    }
                }
                if (duplicate)
                    yield return CommandTextIssue.DuplicateCondition;
                if (contradiction)
                    yield return CommandTextIssue.ContradictoryCondition;
                if (notEqualJoinedByOr)
                    yield return CommandTextIssue.NotEqualJoinedByOr;

                // IS NULL を調べる列やパラメーターを、もう一方の条件で比べているか (A IS NULL AND A = 1、 B IS NULL AND A = B など)。
                // NULL との比較は真にならないため、演算子や比べる相手を問わず矛盾する。
                static bool ComparesNullReference(NormalizedCondition nullCheck, NormalizedCondition comparison)
                    => nullCheck.Operator == "IS NULL"
                        && comparison.Operator is not ("IS NULL" or "IS NOT NULL")
                        && (comparison.Left == nullCheck.Left || comparison.Right == nullCheck.Left);

                // 違う数値と比べる条件で、範囲が重ならないか (A > 10 AND A < 5、 A = 1 AND A > 5 など)。同じ数値と比べる条件は Conflicts で判定する。
                // 文字列の大小は照合順序によって変わるため、数値だけを対象とする。列が整数とは限らないため、 A > 1 AND A < 2 は重なるものとする。
                static bool AreDisjointRanges(NormalizedCondition first, NormalizedCondition second)
                {
                    static bool HasUpperBound(NormalizedCondition condition) => condition.Operator is "=" or "<" or "<=";
                    static bool HasLowerBound(NormalizedCondition condition) => condition.Operator is "=" or ">" or ">=";

                    if (first.Literal is not decimal x || second.Literal is not decimal y)
                        return false;
                    return x < y
                        ? HasUpperBound(first) && HasLowerBound(second)
                        : HasLowerBound(first) && HasUpperBound(second);
                }

                // 同じ値と比べる条件同士で、 AND で結ぶと決して真にならない演算子の組み合わせか。
                static bool Conflicts(string first, string second) => first switch
                {
                    "=" => second is "<>" or "<" or ">",
                    "<>" => second == "=",
                    "<" => second is "=" or ">" or ">=",
                    ">" => second is "=" or "<" or "<=",
                    "<=" => second == ">",
                    ">=" => second == "<",
                    "IS NULL" => second == "IS NOT NULL",
                    "IS NOT NULL" => second == "IS NULL",
                    _ => false,
                };

                // 確実に違う値と言えるリテラル同士か。型の違うリテラル (1 と '1' など) は、変換によって等しくなることがあるため含めない。
                static bool AreDifferentLiterals(object? first, object? second) => first switch
                {
                    decimal x when second is decimal y => x != y,
                    string x when second is string y => AreDifferentStrings(x, y),
                    bool x when second is bool y => x != y,
                    _ => false,
                };

                // 照合順序によっては、末尾の空白 (SQL Server など)、かなや全角と半角 (Japanese_CI_AS など)、アクセントの違いを無視して等しくなる。
                // 確実に違うと言えるよう、 ASCII だけの文字列を、末尾の空白を除き、大文字と小文字を区別せずに比べる。
                // リテラルは引用符を含むため、閉じる引用符を除いてから末尾の空白を除く。
                static bool AreDifferentStrings(string first, string second)
                    => IsAscii(first) && IsAscii(second)
                        && !string.Equals(first.Substring(0, first.Length - 1).TrimEnd(' '), second.Substring(0, second.Length - 1).TrimEnd(' '), StringComparison.OrdinalIgnoreCase);
            }
        }

        // 比較しやすいようにオペランドの順序と演算子をそろえた単純な条件。
        private readonly struct NormalizedCondition(string left, string op, string? right = null, object? literal = null)
        {
            public string Left { get; } = left;

            public string Operator { get; } = op;

            public string? Right { get; } = right;

            public object? Literal { get; } = literal;
        }
    }
}
#endif
