#if COMMAND_TEXT_VALIDATION
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // ORDER BY / GROUP BY 句を終わらせる語。ウィンドウフレームの始まりも含む。
        private static readonly string[] s_orderOrGroupByEndWords =
        [
            "HAVING", "ORDER", "WINDOW", "QUALIFY", "UNION", "INTERSECT", "EXCEPT", "MINUS", "LIMIT", "OFFSET", "FETCH", "FOR", "OPTION",
            "RETURNING", "INTO", "WITH", "ROWS", "RANGE", "GROUPS", "SELECT", "INSERT", "UPDATE", "DELETE", "MERGE", "EXEC", "EXECUTE"
        ];

        private static readonly string[]?[] s_orderOrGroupByEndWordsByFirstChar = GroupByFirstChar(s_orderOrGroupByEndWords);

        // ORDER BY / GROUP BY 句の中の、文字列リテラルかパラメーターだけの項目を検出する。
        private IEnumerable<CommandTextIssue> FindOrderOrGroupByProblems()
        {
            bool IsOrderOrGroupByItemEnd(int index)
                => index >= _tokens.Count
                    || _tokens[index].Kind is SqlTokenKind.Comma or SqlTokenKind.CloseParenthesis or SqlTokenKind.Semicolon
                    || IsWord(index, "ASC") || IsWord(index, "DESC") || IsWord(index, "NULLS")
                    || IsAnyWord(index, s_orderOrGroupByEndWordsByFirstChar);

            // @p か $1 の形のパラメーターか。 SQL Server のシステム関数 (@@SPID など) と疑似列 ($IDENTITY など) は含めない。
            bool IsPrefixedParameter(int index)
            {
                if (!Is(index, SqlTokenKind.Word) || _tokens[index].Length < 2)
                    return false;
                int start = _tokens[index].Start;
                char second = _commandText[start + 1];
                return _commandText[start] switch
                {
                    '@' => second != '@',
                    '$' => second is >= '0' and <= '9',
                    _ => false,
                };
            }

            // パラメーター (@p、 $1、 ?、 :p) を読む。
            bool TryReadParameter(ref int index)
            {
                if (IsPrefixedParameter(index) || IsSymbol(index, '?'))
                {
                    index++;
                    return true;
                }
                if (IsSymbol(index, ':') && Is(index + 1, SqlTokenKind.Word) && FollowsWithoutSpace(index + 1))
                {
                    index += 2;
                    return true;
                }
                return false;
            }

            // COLLATE と照合順序の名前 (NOCASE、 "en-x-icu"、 pg_catalog."C" など) があれば飛ばす。
            bool TrySkipCollation(ref int index)
            {
                if (!IsWord(index, "COLLATE"))
                    return true;
                index++;
                return TryReadReference(ref index, out _);
            }

            // 項目を囲む括弧を 1 段ずつ閉じながら、括弧の内側と外側の COLLATE を飛ばす ((@p COLLATE NOCASE)、 (@p) COLLATE NOCASE など)。
            bool TrySkipCloseRoundParenthesesAndCollations(ref int index, int depth)
            {
                for (; depth > 0; depth--)
                {
                    if (!TrySkipCollation(ref index) || !TrySkipCloseRoundParentheses(ref index, 1))
                        return false;
                }
                return TrySkipCollation(ref index);
            }

            // 項目が (囲む括弧と COLLATE を除いて) 文字列リテラルかパラメーターだけの場合に、その理由を返す。
            // COLLATE の後に演算子などが続く場合 (@p COLLATE NOCASE = A など) は、式の一部のため対象外とする。
            CommandTextIssue? FindItemProblem(int index, bool isInWindow)
            {
                int depth = SkipOpenRoundParentheses(ref index);
                CommandTextIssue reason;
                if (TryReadStringLiteral(ref index, out _))
                    reason = CommandTextIssue.StringLiteralInOrderOrGroupByClause;
                // SQL Server では、順序を決めないことを表すために OVER (ORDER BY @x) と書くことがあるため、ウィンドウの定義の中のパラメーターは対象外とする。
                else if (!isInWindow && TryReadParameter(ref index))
                    reason = CommandTextIssue.ParameterInOrderOrGroupByClause;
                else
                    return null;
                return TrySkipCloseRoundParenthesesAndCollations(ref index, depth) && IsOrderOrGroupByItemEnd(index) ? reason : null;
            }

            // ウィンドウの定義 (OVER (...)、 WINDOW W AS (...)) の括弧か。 AS の後の括弧は、 CTE (WITH X AS (SELECT ...)、 WITH X AS (WITH ...)) を除く。
            bool IsWindowDefinition(int openIndex)
                => IsWord(openIndex - 1, "OVER")
                    || (IsWord(openIndex - 1, "AS") && !IsWord(openIndex + 1, "SELECT") && !IsWord(openIndex + 1, "WITH"));

            Stack<OrderOrGroupByLevel>? outer = null;
            var level = OrderOrGroupByLevel.Outside;
            for (int i = 0; i < _tokens.Count; i++)
            {
                // 項目は、 ( や N、 : からも始まる (('A')、 N'A'、 :p など) ため、字句の種類で分ける前に判定する。
                if (i == level.ItemIndex && FindItemProblem(i, level.IsInWindow) is { } reason)
                    yield return reason;

                switch (_tokens[i].Kind)
                {
                    case SqlTokenKind.OpenParenthesis:
                        (outer ??= new()).Push(level);
                        level = new OrderOrGroupByLevel(isInClause: false, itemIndex: -1, isInWindow: IsWindowDefinition(i));
                        break;
                    case SqlTokenKind.CloseParenthesis when outer is { Count: > 0 }:
                        level = outer.Pop();
                        break;
                    case SqlTokenKind.Semicolon:
                        outer?.Clear();
                        level = OrderOrGroupByLevel.Outside;
                        break;
                    case SqlTokenKind.Comma:
                        if (level.IsInClause)
                            level.ItemIndex = i + 1;
                        break;
                    case SqlTokenKind.Word:
                        if (IsWord(i, "CASE"))
                        {
                            (outer ??= new()).Push(level);
                            level = OrderOrGroupByLevel.Outside;
                        }
                        else if (IsWord(i, "END"))
                        {
                            if (outer is { Count: > 0 })
                                level = outer.Pop();
                        }
                        else if (IsWord(i, "BY") && (IsWord(i - 1, "ORDER") || IsWord(i - 1, "GROUP")))
                        {
                            int itemIndex = IsWord(i - 1, "GROUP") && (IsWord(i + 1, "ALL") || IsWord(i + 1, "DISTINCT")) ? i + 2 : i + 1;
                            level = new OrderOrGroupByLevel(isInClause: true, itemIndex: itemIndex, isInWindow: level.IsInWindow);
                        }
                        else if (level.IsInClause && i != level.ItemIndex && !IsSymbol(i - 1, '.') && IsAnyWord(i, s_orderOrGroupByEndWordsByFirstChar))
                        {
                            level = OrderOrGroupByLevel.Outside;
                        }
                        break;
                }
            }
        }

        // ORDER BY / GROUP BY 句の検出で、括弧や CASE の段ごとに持つ状態。
        private struct OrderOrGroupByLevel(bool isInClause, int itemIndex, bool isInWindow = false)
        {
            public static OrderOrGroupByLevel Outside { get; } = new(isInClause: false, itemIndex: -1);

            public bool IsInClause { get; } = isInClause;

            // ウィンドウの定義 (OVER (...) など) の括弧の直下か。
            public bool IsInWindow { get; } = isInWindow;

            // ORDER BY / GROUP BY 句の項目が始まるトークンの位置。該当しない場合は -1。
            public int ItemIndex { get; set; } = itemIndex;
        }
    }
}
#endif
