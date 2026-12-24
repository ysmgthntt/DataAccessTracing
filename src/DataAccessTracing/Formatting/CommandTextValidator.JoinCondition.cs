#if COMMAND_TEXT_VALIDATION
namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // ON の条件の中で、列ではないと分かる語 (DISTINCT と FROM は IS DISTINCT FROM の一部)。値と値の間に書く演算子は、 IsInfixOperator で判定する。
        private static readonly string[] s_nonColumnWords = ["NOT", "DISTINCT", "FROM", "NULL", "TRUE", "FALSE"];

        // 結合先のテーブルを一度も参照せず、ほかのテーブルの列同士を比べている結合の ON があるか。
        // ON をコピーして直し忘れた誤り (JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id など) で、結合先のすべての行と結合される。
        private bool HasJoinConditionWithoutJoinedTable()
        {
            for (int i = 0; i < _tokens.Count; i++)
            {
                if ((IsWord(i, "JOIN") || IsWord(i, "STRAIGHT_JOIN")) && !IsJoinWithoutOn(i))
                {
                    int index = i + 1;
                    if (TryReadJoinedTable(ref index, out var table, out var alias) && ComparesOnlyOtherTables(index + 1, table, alias))
                        return true;
                }
            }
            return false;

            // 引用符とスキーマ名を除いた名前。 Oracle のデータベースリンク (V@remote) は、 @ の前を名前とする。
            string GetName(int index)
            {
                var token = _tokens[index];
                string text = _commandText.Substring(token.Start, token.Length);
                if (token.Kind == SqlTokenKind.Quoted)
                    return text.Trim('"', '`', '[', ']');
                int linkIndex = text.IndexOf('@', 1);
                return linkIndex < 0 ? text : text.Substring(0, linkIndex);
            }

            // JOIN の直後から、テーブルか派生テーブル、別名、テーブルヒントの順に読み、 index を ON に進める。
            // 直後が ON にならない結合は、 ON がこの結合のものと限らない (JOIN U JOIN V ON ... ON ...、 JOIN V USING (Id) など) か、
            // 結合先の中に条件を書ける (LATERAL (...) や関数) か、読み取れない指定がある (インデックスヒントなど) ため対象外とする。
            bool TryReadJoinedTable(ref int index, out string? table, out string? alias)
            {
                table = null;
                alias = null;
                if (IsOpenRoundParenthesis(index))
                    SkipParentheses(ref index);
                else if (TryReadReference(ref index, out _))
                    table = GetName(index - 1);
                else
                    return false;

                // 別名を付けた結合先は、元のテーブル名では参照できない。自己結合 (FROM T JOIN T X ON T.ParentId = T.Id) では、元のテーブル名はもう一方のテーブルを指す。
                // ただし、 AS のない FINAL は、別名ではなく ClickHouse の指定 (JOIN V FINAL ON V.Id = ...) のこともあるため、どちらの名前も結合先とみなす。
                bool hasAs = IsWord(index, "AS");
                if (hasAs)
                    index++;
                bool mayNotBeAlias = !hasAs && IsWord(index, "FINAL");
                if (!IsWord(index, "ON") && !IsWord(index, "WITH") && TryReadReference(ref index, out _))
                {
                    alias = GetName(index - 1);
                    if (!mayNotBeAlias)
                        table = null;
                }

                // SQL Server のテーブルヒント (WITH (NOLOCK) と、 WITH を省いた古い書き方の (NOLOCK))。
                if (IsWord(index, "WITH"))
                {
                    index++;
                    SkipParentheses(ref index);
                }
                else if (IsOpenRoundParenthesis(index) && IsWord(index + 1, "NOLOCK"))
                {
                    SkipParentheses(ref index);
                }
                return (table ?? alias) is not null && IsWord(index, "ON");

                void SkipParentheses(ref int index)
                {
                    int depth = 0;
                    do
                    {
                        if (Is(index, SqlTokenKind.OpenParenthesis))
                            depth++;
                        else if (Is(index, SqlTokenKind.CloseParenthesis))
                            depth--;
                        index++;
                    }
                    while (depth > 0 && index < _tokens.Count);
                }
            }

            // index から始まる ON の条件が、列同士を比べていて、結合先を一度も参照していないか。
            // 結合先の列かもしれない語 (修飾のない列) や、読み取れない語 (副問い合わせの SELECT や CASE など) があれば false を返す。
            // 列同士を比べない条件 (LEFT JOIN V ON T.Kind = 1 など) は、結合するかどうかを切り替える書き方のため対象外とする。
            bool ComparesOnlyOtherTables(int index, string? table, string? alias)
            {
                bool comparesColumns = false;
                int columnEnd = -1;
                int depth = 0;
                while (index < _tokens.Count && !(depth == 0 && IsJoinConditionEnd(index)))
                {
                    if (Is(index, SqlTokenKind.OpenParenthesis))
                    {
                        depth++;
                        index++;
                    }
                    else if (Is(index, SqlTokenKind.CloseParenthesis))
                    {
                        depth--;
                        index++;
                    }
                    // 名前付きパラメーター (:p)。 PostgreSQL の型変換 (::int) の型名も、同じく列ではない。
                    else if (IsSymbol(index, ':') && Is(index + 1, SqlTokenKind.Word) && FollowsWithoutSpace(index + 1))
                    {
                        index += 2;
                    }
                    else if (Is(index, SqlTokenKind.Other) || Is(index, SqlTokenKind.Comma) || IsDigits(index)
                        || IsAnyWord(index, s_nonColumnWords) || IsInfixOperator(index))
                    {
                        index++;
                    }
                    else if (!TryReadStringLiteral(ref index, out _))
                    {
                        int start = index;
                        if (!TryReadReference(ref index, out var reference))
                            return false;
                        // 結合先の名前は、先頭 (V.Id、 V.Data.value(...)) にも途中 (dbo.V.Id) にも現れるため、最後以外のすべての部分を調べる。
                        for (int part = start; part < index - 1; part += 2)
                        {
                            if (IsJoinedTable(GetName(part)))
                                return false;
                        }
                        if (IsOpenRoundParenthesis(index) || IsParameter(reference))
                            continue;
                        bool isQualified = index - start > 1;
                        if (!isQualified)
                            return false;
                        comparesColumns |= columnEnd >= 0 && TryReadOperator(ref columnEnd, out _) && columnEnd == start;
                        columnEnd = index;
                    }
                }
                return comparesColumns;

                bool IsJoinedTable(string name)
                    => string.Equals(name, table, StringComparison.OrdinalIgnoreCase) || string.Equals(name, alias, StringComparison.OrdinalIgnoreCase);

                // $ で始まる名前は、列名にできるデータベースもあるため、 $1 のような番号だけをパラメーターとする。
                static bool IsParameter(string reference)
                    => reference[0] == '@' || (reference[0] == '$' && reference.Length > 1 && reference[1] is >= '0' and <= '9');

                bool IsJoinConditionEnd(int index)
                    => _tokens[index].Kind is SqlTokenKind.CloseParenthesis or SqlTokenKind.Comma or SqlTokenKind.Semicolon
                        || ((IsConditionClauseWord(index) || IsOtherClauseWord(index) || IsAnyWord(index, s_joinModifierWords))
                            && !IsQualifierSeparator(index + 1)
                            && !IsOperandStart(index));
            }
        }
    }
}
#endif
