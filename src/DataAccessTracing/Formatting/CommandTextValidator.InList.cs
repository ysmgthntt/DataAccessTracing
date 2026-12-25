#if COMMAND_TEXT_VALIDATION
namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // IN / NOT IN のリストに、カンマなしで並んだ文字列リテラル (IN ('a' 'b', 'c') など) があるか。
        // MySQL と PostgreSQL (間に改行がある場合) では、 1 つの文字列 ('ab') につながる。
        // リストの外では、長い文字列を分けて書くことがあるため、リストの直下だけを対象とする。
        private bool HasMissingCommaInList()
        {
            for (int i = 0; i < _tokens.Count; i++)
            {
                // 副問い合わせでは、 SELECT 'a' 'b' の 'b' が別名になるデータベースがある。
                if (IsWord(i, "IN") && IsOpenRoundParenthesis(i + 1)
                    && !IsWord(i + 2, "SELECT") && !IsWord(i + 2, "WITH")
                    && HasAdjacentStringLiterals(i + 1))
                    return true;
            }
            return false;

            bool HasAdjacentStringLiterals(int openIndex)
            {
                int depth = 0;
                int index = openIndex;
                do
                {
                    if (Is(index, SqlTokenKind.OpenParenthesis))
                    {
                        depth++;
                    }
                    else if (Is(index, SqlTokenKind.CloseParenthesis))
                    {
                        depth--;
                    }
                    else if (depth == 1)
                    {
                        int next = index;
                        if (TryReadStringLiteral(ref next, out _) && TryReadStringLiteral(ref next, out _))
                            return true;
                    }
                    index++;
                }
                while (depth > 0 && index < _tokens.Count);
                return false;
            }
        }
    }
}
#endif
