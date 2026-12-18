#if COMMAND_TEXT_VALIDATION
namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // 文の始まりの語。 SQL Server ではセミコロンなしで文を続けられるため、 UPDATE / DELETE の文の終わりの判定に使う。
        // WITH はテーブルヒント (UPDATE T WITH (ROWLOCK) ...) と区別できないため含めない。
        private static readonly string[] s_statementStartWords = ["SELECT", "INSERT", "UPDATE", "DELETE", "MERGE"];

        // WHERE のない UPDATE / DELETE は、すべての行が対象になる可能性がある。
        private bool HasUpdateOrDeleteWithoutWhere()
        {
            // 文の主となる UPDATE / DELETE か。文の先頭か、 WITH 句 (WITH X AS (...)) の直後か、
            // PostgreSQL の CTE の中 (WITH X AS (DELETE ...)、 AS MATERIALIZED (...)) の場合だけとし、
            // SELECT ... FOR UPDATE、 ON DELETE CASCADE、 ON DUPLICATE KEY UPDATE、 MERGE の THEN UPDATE などを除く。
            bool IsStatementVerb(int index, int statementStart, int parenthesisDepth)
                => (IsWord(index, "UPDATE") || IsWord(index, "DELETE"))
                    && (parenthesisDepth == 0
                        ? index == statementStart || (IsWord(statementStart, "WITH") && Is(index - 1, SqlTokenKind.CloseParenthesis))
                        : Is(index - 1, SqlTokenKind.OpenParenthesis) && (IsWord(index - 2, "AS") || IsWord(index - 2, "MATERIALIZED")));

            // 文の終わり (セミコロン、次の文の始まり、 CTE を閉じる括弧) までに、括弧の外の WHERE か内部結合の ON があるか。
            // 内部結合の ON は行を絞り込む (SQL Server の UPDATE ... FROM T JOIN U ON ...、 MySQL の UPDATE T JOIN U ON ... SET ...)。
            // 条件全体が常に真の ON (JOIN U ON 1 = 1) も絞り込みとみなすため、すべての行が対象でも検出しない (AlwaysTrueCondition も結合の ON は対象外)。
            // LATERAL の結合 (JOIN LATERAL (...) X ON TRUE) は ON TRUE でも行を絞り込むことがあり、誤検出を避けるため区別しない。
            // 外部結合 (LEFT / RIGHT / FULL [OUTER] JOIN) の ON は、結合されない側の行も残すため絞り込みとみなさない。
            // 副問い合わせの中の WHERE (SET A = (SELECT ... WHERE ...)) は、 UPDATE / DELETE の対象を絞り込まない。
            bool HasFilter(int index)
            {
                // MERGE は結合ヒント (LEFT MERGE JOIN) の場合を除く。 SET NOCOUNT ON の ON は、結合の ON ではなく次の文の一部。
                bool IsStatementEnd(int index)
                    => Is(index, SqlTokenKind.Semicolon)
                        || (Array.Exists(s_statementStartWords, word => IsWord(index, word)) && !IsWord(index + 1, "JOIN"))
                        || IsOnOfSetNocountOn(index);

                // JOIN の前の語から外部結合か。 SQL Server の結合ヒント (LEFT HASH JOIN、 LEFT OUTER MERGE JOIN など) は飛ばす。
                bool IsOuterJoin(int index)
                {
                    if (Array.Exists(s_joinHintWords, word => IsWord(index, word)))
                        index--;
                    return IsWord(index, "LEFT") || IsWord(index, "RIGHT") || IsWord(index, "FULL") || IsWord(index, "OUTER");
                }

                bool isOuterJoin = false;
                for (int depth = 0; index < _tokens.Count && depth >= 0 && !(depth == 0 && IsStatementEnd(index)); index++)
                {
                    if (Is(index, SqlTokenKind.OpenParenthesis))
                        depth++;
                    else if (Is(index, SqlTokenKind.CloseParenthesis))
                        depth--;
                    else if (depth > 0)
                        continue;
                    else if (IsWord(index, "JOIN"))
                        isOuterJoin = IsOuterJoin(index - 1);
                    else if (IsWord(index, "WHERE") || (IsWord(index, "ON") && !isOuterJoin))
                        return true;
                }
                return false;
            }

            int parenthesisDepth = 0;
            int statementStart = 0;
            for (int i = 0; i < _tokens.Count; i++)
            {
                if (Is(i, SqlTokenKind.OpenParenthesis))
                {
                    parenthesisDepth++;
                }
                else if (Is(i, SqlTokenKind.CloseParenthesis))
                {
                    parenthesisDepth--;
                }
                else if (Is(i, SqlTokenKind.Semicolon))
                {
                    parenthesisDepth = 0;
                    statementStart = i + 1;
                }
                else if (parenthesisDepth == 0 && IsOnOfSetNocountOn(i))
                {
                    statementStart = i + 1;
                }
                else if (IsStatementVerb(i, statementStart, parenthesisDepth) && !IsUpdateStatistics(i) && !HasFilter(i + 1))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
#endif
