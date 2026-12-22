#if COMMAND_TEXT_VALIDATION
namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // 比較演算子で NULL と比較する条件、 CASE の WHEN NULL、 IN / NOT IN のリスト内の NULL は、 IS NULL / IS NOT NULL の書き間違い。比較の結果は UNKNOWN になり、真にならない。
        private bool HasNullComparison()
        {
            // NULL (または NULL を囲む括弧) の直前 (direction が -1) または直後 (1) に、比較演算子があるか。
            // 記号の並び全体で判定し、 <=> (MySQL の NULL 安全な等価比較) や := (代入) の一部は比較演算子とみなさない。
            bool IsNextToComparisonOperator(int index, int direction)
            {
                int position = index + direction;
                if (!Is(position, SqlTokenKind.Other))
                    return false;
                int start = position;
                int end = position;
                for (int next = position + direction; Is(next, SqlTokenKind.Other) && FollowsWithoutSpace(Math.Max(position, next)); position = next, next += direction)
                {
                    if (direction < 0)
                        start = next;
                    else
                        end = next;
                }
                char first = _commandText[_tokens[start].Start];
                return (end - start) switch
                {
                    0 => ToComparisonOperator(first) is not null,
                    1 => ToComparisonOperator(first, _commandText[_tokens[end].Start]) is not null,
                    _ => false,
                };
            }

            // 条件の始まり (WHERE などの句、 AND / OR / NOT、外側の括弧、引数の区切り) か。
            bool IsConditionStart(int index)
                => IsOpenRoundParenthesis(index) || Is(index, SqlTokenKind.Comma)
                    || IsConditionClauseWord(index)
                    || IsWord(index, "AND") || IsWord(index, "OR") || IsWord(index, "NOT");

            // NULL だけを囲む丸括弧を外側へたどり、括弧の前後に比較演算子があるか ((NULL) = A、 A = ((NULL)) など)。
            // 括弧の後の演算子は、括弧の前が条件の始まりの場合だけ比較とみなす。
            // 関数名の後の括弧 (F(NULL) = A) は引数のため、 F(NULL) 全体が比較の左辺になる。
            bool IsParenthesizedNullComparison(int index)
            {
                for (int first = index - 1, last = index + 1; IsOpenRoundParenthesis(first) && IsCloseRoundParenthesis(last); first--, last++)
                {
                    if (IsNextToComparisonOperator(first, -1) || (IsConditionStart(first - 1) && IsNextToComparisonOperator(last, 1)))
                        return true;
                }
                return false;
            }

            // NULL だけを囲む丸括弧を、指定した深さの分だけ外側へたどる。
            bool TryUnwrapNullParentheses(int index, int depth, out int first, out int last)
            {
                first = index;
                last = index;
                if (depth < 0)
                    return false;
                while (depth > 0 && IsOpenRoundParenthesis(first - 1) && IsCloseRoundParenthesis(last + 1))
                {
                    first--;
                    last++;
                    depth--;
                }
                return depth == 0;
            }

            // CASE の WHEN 句の直下に単独の NULL (NULL だけを囲む丸括弧や、複数値 WHEN 1, NULL を含む) があるか。
            // 単純 CASE (CASE A WHEN NULL) は = で比較されるため一致せず、検索 CASE (CASE WHEN NULL) も真にならない。
            bool IsWhenNull(int index, int whenParenthesisDepth)
                => TryUnwrapNullParentheses(index, whenParenthesisDepth, out int first, out int last)
                    && (IsWord(first - 1, "WHEN") || Is(first - 1, SqlTokenKind.Comma))
                    && (IsWord(last + 1, "THEN") || Is(last + 1, SqlTokenKind.Comma));

            // IN / NOT IN のリストの直下に単独の NULL (NULL だけを囲む丸括弧を含む) があるか。
            // IN (1, NULL) の NULL は一致せず、 NOT IN (1, NULL) はどの行でも真にならない。
            bool IsInNull(int index, int inListParenthesisDepth)
                => TryUnwrapNullParentheses(index, inListParenthesisDepth, out int first, out int last)
                    && (IsOpenRoundParenthesis(first - 1) || Is(first - 1, SqlTokenKind.Comma))
                    && (IsCloseRoundParenthesis(last + 1) || Is(last + 1, SqlTokenKind.Comma));

            static int Deepen(int depth) => depth >= 0 ? depth + 1 : -1;

            // 括弧と CASE の外側で、条件を書く句の中だったかと、 WHEN 句・ IN (...) リストからの括弧の深さを保存する。
            // 括弧は条件のまとまりのこともあるため中も同じ句とし、副問い合わせは中の SELECT で条件の外になる。
            // CASE の中は WHEN から THEN までだけを条件とする。
            Stack<NullComparisonLevel>? outer = null;
            var level = NullComparisonLevel.Outside;
            for (int i = 0; i < _tokens.Count; i++)
            {
                switch (_tokens[i].Kind)
                {
                    case SqlTokenKind.OpenParenthesis:
                        (outer ??= new()).Push(level);
                        int whenDepth = Deepen(level.WhenParenthesisDepth);
                        int inListDepth = level.IsInCondition && IsOpenRoundParenthesis(i) && IsWord(i - 1, "IN")
                            ? 0
                            : Deepen(level.InListParenthesisDepth);
                        level = new NullComparisonLevel(level.IsInCondition, whenDepth, inListDepth);
                        break;
                    case SqlTokenKind.CloseParenthesis when outer is { Count: > 0 }:
                        level = outer.Pop();
                        break;
                    case SqlTokenKind.Semicolon:
                        outer?.Clear();
                        level = NullComparisonLevel.Outside;
                        break;
                    case SqlTokenKind.Word:
                        if (IsWord(i, "CASE"))
                        {
                            (outer ??= new()).Push(level);
                            level = NullComparisonLevel.Outside;
                        }
                        else if (IsWord(i, "END"))
                        {
                            if (outer is { Count: > 0 })
                                level = outer.Pop();
                        }
                        else if (IsConditionClauseWord(i))
                        {
                            level = new NullComparisonLevel(isInCondition: true, whenParenthesisDepth: IsWord(i, "WHEN") ? 0 : -1, inListParenthesisDepth: -1);
                        }
                        else if (IsOtherClauseWord(i))
                        {
                            level = NullComparisonLevel.Outside;
                        }
                        else if (level.IsInCondition && IsWord(i, "NULL")
                            && (IsNextToComparisonOperator(i, -1) || IsNextToComparisonOperator(i, 1) || IsParenthesizedNullComparison(i)
                                || IsWhenNull(i, level.WhenParenthesisDepth) || IsInNull(i, level.InListParenthesisDepth)))
                        {
                            return true;
                        }
                        break;
                }
            }
            return false;
        }

        // NULL との比較の検出で、括弧や CASE の段ごとに持つ状態。
        private readonly struct NullComparisonLevel(bool isInCondition, int whenParenthesisDepth, int inListParenthesisDepth)
        {
            public static NullComparisonLevel Outside { get; } = new(false, -1, -1);

            public bool IsInCondition { get; } = isInCondition;

            // WHEN 句の中にいるときの、 WHEN からの括弧の深さ。 WHEN 句の外では -1。
            public int WhenParenthesisDepth { get; } = whenParenthesisDepth;

            // IN (...) リストの中にいるときの、 IN ( からの括弧の深さ。 IN (...) リストの外では -1。
            public int InListParenthesisDepth { get; } = inListParenthesisDepth;
        }
    }
}
#endif
