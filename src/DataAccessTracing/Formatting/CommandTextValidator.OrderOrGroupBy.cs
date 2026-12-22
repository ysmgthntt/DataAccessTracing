#if COMMAND_TEXT_VALIDATION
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

        // ORDER BY / GROUP BY 句に単独の文字列リテラルがあるかを調べる。
        private bool HasStringLiteralInOrderOrGroupByClause()
        {
            bool IsOrderOrGroupByItemEnd(int index)
                => index >= _tokens.Count
                    || _tokens[index].Kind is SqlTokenKind.Comma or SqlTokenKind.CloseParenthesis or SqlTokenKind.Semicolon
                    || IsWord(index, "ASC") || IsWord(index, "DESC") || IsWord(index, "NULLS") || IsWord(index, "COLLATE")
                    || IsAnyWord(index, s_orderOrGroupByEndWordsByFirstChar);

            bool IsStandaloneStringLiteralItem(int index)
            {
                int depth = SkipOpenRoundParentheses(ref index);
                if (!Is(index, SqlTokenKind.Quoted) || _commandText[_tokens[index].Start] != '\'')
                    return false;

                index++;
                return TrySkipCloseRoundParentheses(ref index, depth) && IsOrderOrGroupByItemEnd(index);
            }

            Stack<OrderOrGroupByLevel>? outer = null;
            var level = OrderOrGroupByLevel.Outside;
            for (int i = 0; i < _tokens.Count; i++)
            {
                switch (_tokens[i].Kind)
                {
                    case SqlTokenKind.OpenParenthesis:
                        if (i == level.ItemIndex && IsStandaloneStringLiteralItem(i))
                            return true;
                        (outer ??= new()).Push(level);
                        level = OrderOrGroupByLevel.Outside;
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
                    case SqlTokenKind.Quoted:
                        if (i == level.ItemIndex && IsStandaloneStringLiteralItem(i))
                            return true;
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
                            level = new OrderOrGroupByLevel(isInClause: true, itemIndex: itemIndex);
                        }
                        else if (level.IsInClause && i != level.ItemIndex && !IsSymbol(i - 1, '.') && IsAnyWord(i, s_orderOrGroupByEndWordsByFirstChar))
                        {
                            level = OrderOrGroupByLevel.Outside;
                        }
                        break;
                }
            }
            return false;
        }

        // ORDER BY / GROUP BY 句の検出で、括弧や CASE の段ごとに持つ状態。
        private struct OrderOrGroupByLevel(bool isInClause, int itemIndex)
        {
            public static OrderOrGroupByLevel Outside { get; } = new(isInClause: false, itemIndex: -1);

            public bool IsInClause { get; } = isInClause;

            // ORDER BY / GROUP BY 句の項目が始まるトークンの位置。該当しない場合は -1。
            public int ItemIndex { get; set; } = itemIndex;
        }
    }
}
#endif
