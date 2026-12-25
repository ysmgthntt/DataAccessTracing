#if COMMAND_TEXT_VALIDATION
namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // CTE の副問い合わせの直前の語 (WITH X AS (SELECT ...)、 AS MATERIALIZED (SELECT ...) など)。
        private static readonly string[] s_cteLeadingWords = ["AS", "MATERIALIZED"];

        private static readonly string[] s_setOperatorWords = ["UNION", "INTERSECT", "EXCEPT", "MINUS"];

        // 直後にテーブル名、関数名、別名のどれかを書く語。 FROM とカンマは、 IsOperandStart で判定する。
        private static readonly string[] s_tableNameLeadingWords = ["AS", "JOIN", "STRAIGHT_JOIN", "APPLY"];

        // ORDER BY のない OFFSET (MySQL と SQLite の LIMIT 20, 10 を含む) があるか。
        // 行の順序が決まらないため、ページごとに実行すると、同じ行が別のページにも出たり、どのページにも出ない行ができたりする。
        private bool HasOffsetWithoutOrderBy()
        {
            // 件数の式全体が、 1 桁の数値 digit か。 (0) の不要な括弧は外す。 0 + 20 のような式や、 1 PERCENT は含めない。
            bool IsRowCount(int index, char digit)
            {
                int parenthesisCount = SkipOpenRoundParentheses(ref index);
                if (!Is(index, SqlTokenKind.Word) || _tokens[index].Length != 1 || _commandText[_tokens[index].Start] != digit)
                    return false;
                index++;
                return TrySkipCloseRoundParentheses(ref index, parenthesisCount)
                    && !Is(index, SqlTokenKind.Other) && !IsWord(index, "PERCENT");
            }

            // 件数の始まり (数値かパラメーター) を読む。
            bool TryReadRowCount(ref int index)
            {
                if (!IsDigits(index))
                    return TryReadParameter(ref index);
                index++;
                return true;
            }

            // OFFSET 句か。直後が件数なら、 Offset という名前の列や別名ではない (T.Offset ? 'a' の ? は、パラメーターではなく jsonb の演算子)。
            // 括弧で始まる式 (OFFSET (@page - 1) * @size) は、関数 (Offset(A)) や、テーブル名 (INSERT INTO Offset (A))、別名 (AS Offset(A)) と区別する。
            bool IsOffsetClause(int index, bool isAfterFrom)
            {
                int next = index + 1;
                return IsWord(index, "OFFSET")
                    && (TryReadRowCount(ref next)
                        || (isAfterFrom && IsOpenRoundParenthesis(next) && !IsOperandStart(index) && !IsAnyWord(index - 1, s_tableNameLeadingWords)));
            }

            // FETCH NEXT 1 ROW ONLY か、件数を省略した FETCH FIRST ROW ONLY か。 ROW と ROWS は同じ意味で、件数を省略すると 1 行になる。
            bool IsSingleRowFetch(int index)
                => IsWord(index, "FETCH") && (IsWord(index + 1, "FIRST") || IsWord(index + 1, "NEXT"))
                    && (IsWord(index + 2, "ROW") || IsWord(index + 2, "ROWS") || IsRowCount(index + 2, '1'));

            bool IsFromClause(int index) => IsWord(index, "FROM") && !IsFromOfDistinctFrom(index);

            // 集合演算か。 BigQuery の SELECT * EXCEPT (A) は含めない。
            bool IsSetOperator(int index) => IsAnyWord(index, s_setOperatorWords) && !IsSymbol(index - 1, '*');

            // FROM 句の、テーブルを書く位置の括弧か。副問い合わせのほか、結合やテーブルの並び ((T JOIN U ON ...)、 (T, U) など) も囲む。
            // LATERAL (SELECT ...) の ORDER BY は、左側の表の 1 行ごとの並び順で、結果全体の並び順を決めないため含めない。
            bool IsTableParenthesis(int openIndex, bool isInFrom)
                => IsFromClause(openIndex - 1) || IsWord(openIndex - 1, "JOIN") || IsWord(openIndex - 1, "STRAIGHT_JOIN")
                    || (isInFrom && (Is(openIndex - 1, SqlTokenKind.Comma) || IsOpenRoundParenthesis(openIndex - 1)));

            // CTE か、問い合わせ全体を囲む括弧か。
            bool IsQueryParenthesis(int openIndex)
                => (IsWord(openIndex + 1, "SELECT") || IsWord(openIndex + 1, "WITH") || IsOpenRoundParenthesis(openIndex + 1))
                    && (openIndex == 0 || Is(openIndex - 1, SqlTokenKind.Semicolon) || IsOpenRoundParenthesis(openIndex - 1) || IsCloseRoundParenthesis(openIndex - 1)
                        || IsAnyWord(openIndex - 1, s_cteLeadingWords));

            Stack<OffsetLevel>? outer = null;
            var level = new OffsetLevel(isRowSource: false);
            for (int i = 0; i < _tokens.Count; i++)
            {
                switch (_tokens[i].Kind)
                {
                    case SqlTokenKind.OpenParenthesis:
                        (outer ??= new()).Push(level);
                        bool isTableParenthesis = IsTableParenthesis(i, level.IsInFrom);
                        level = new OffsetLevel(isTableParenthesis || IsQueryParenthesis(i)) { IsInFrom = isTableParenthesis };
                        break;
                    case SqlTokenKind.CloseParenthesis when outer is { Count: > 0 }:
                        if (level.HasUnorderedOffset)
                            return true;
                        bool isOrderedSource = level.IsRowSource && level.IsOrdered;
                        level = outer.Pop();
                        level.HasOrderedSource |= isOrderedSource;
                        break;
                    case SqlTokenKind.Semicolon:
                        if (level.HasUnorderedOffset)
                            return true;
                        outer?.Clear();
                        level = new OffsetLevel(isRowSource: false);
                        break;
                    case SqlTokenKind.Word:
                        if (IsFromClause(i))
                        {
                            level.HasFrom = true;
                            level.IsInFrom = true;
                        }
                        else if (IsWord(i, "GROUP") || IsWord(i, "SELECT") || IsWord(i, "VALUES"))
                        {
                            // FROM 句のほかに、カンマで区切って値を並べる句。 SELECT は、 FROM 句の副問い合わせや、 UNION などで続く問い合わせの始まり。
                            level.IsInFrom = false;
                        }
                        else if (IsSetOperator(i))
                        {
                            level.HasSetOperator = true;
                        }
                        else if (IsWord(i, "ORDER"))
                        {
                            level.HasOrderBy = true;
                        }
                        else if (IsOffsetClause(i, level.HasFrom || level.HasSetOperator))
                        {
                            level.HasOffset |= !IsRowCount(i + 1, '0');
                        }
                        else if (IsWord(i, "LIMIT"))
                        {
                            // LIMIT 20, 10 では、カンマの前が飛ばす行数で、後が読む行数。
                            int countIndex = i + 1;
                            if (TryReadRowCount(ref countIndex) && Is(countIndex, SqlTokenKind.Comma))
                            {
                                // カンマの後の副問い合わせは、テーブルではなく件数。
                                // Limit という名前のテーブルや別名 (FROM T Limit, (SELECT ...) X) もあるため、件数が続くこの形だけを FROM 句の終わりとする。
                                level.IsInFrom = false;
                                level.HasOffset |= !IsRowCount(i + 1, '0');
                                level.IsSingleRow |= IsRowCount(countIndex + 1, '1');
                            }
                            else
                            {
                                level.IsSingleRow |= IsRowCount(i + 1, '1');
                            }
                        }
                        else if (IsSingleRowFetch(i))
                        {
                            level.IsSingleRow = true;
                        }
                        break;
                }
            }
            return level.HasUnorderedOffset;
        }

        // ORDER BY のない OFFSET の検出で、括弧の段ごとに持つ状態。
        private struct OffsetLevel(bool isRowSource)
        {
            // 外側の問い合わせが行を読む括弧か。
            // 標準では、中の ORDER BY の並び順は外側に引き継がれないが、期待どおりに動くことが多いため、外側にも ORDER BY があるとみなす。
            public bool IsRowSource { get; } = isRowSource;

            // FROM 句か、それより後か。
            public bool HasFrom { get; set; }

            // FROM 句の中か。カンマの直後の括弧が、テーブルを囲むかを判定するために使う。
            // WHERE や ORDER BY などの中でも true のままだが、検出には影響しない。句の語と同じ名前のテーブル (FROM T Limit, ...) を、句の始まりと誤認しないよう、必要な句だけで false に戻す。
            public bool IsInFrom { get; set; }

            public bool HasSetOperator { get; set; }

            public bool HasOrderBy { get; set; }

            // 外側の問い合わせが行を読む括弧 (FROM の副問い合わせや CTE など) の中に ORDER BY があるか。
            public bool HasOrderedSource { get; set; }

            // OFFSET 0 以外の OFFSET があるか。
            public bool HasOffset { get; set; }

            // LIMIT 1 などで、 1 行だけを読むか。ランダムに 1 行を選ぶ場合や、 n 行より多いかを調べる場合など、並び順を決めなくてよいことがある。
            public bool IsSingleRow { get; set; }

            // 集合演算の結果の並び順は、対象の問い合わせが並んでいても決まらない。
            public readonly bool IsOrdered => HasOrderBy || (HasOrderedSource && !HasSetOperator);

            public readonly bool HasUnorderedOffset => HasOffset && !IsOrdered && !IsSingleRow;
        }
    }
}
#endif
