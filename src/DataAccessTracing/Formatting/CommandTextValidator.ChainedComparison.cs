#if COMMAND_TEXT_VALIDATION
namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // 続けて書いた比較 (1 < A < 10 など) があるか。前の比較の結果 (1 か 0) と最後の値を比べるため、範囲の条件にならない。
        // 代入 (SQL Server の SET @old = A = 5 など) と区別するため、条件の始まり (WHERE などの句と AND / OR / XOR の直後) から読めるものだけを対象とする。
        private bool HasChainedComparison()
        {
            for (int i = 0; i < _tokens.Count; i++)
            {
                if (!IsConditionClauseWord(i) && !IsWord(i, "AND") && !IsWord(i, "OR") && !IsWord(i, "XOR") && !IsLogicalSymbol(i - 1))
                    continue;

                for (int index = i + 1; ; index++)
                {
                    if (IsChainedComparison(index))
                        return true;
                    // 条件を囲む括弧と NOT は、外しながら調べる。
                    if (!IsOpenRoundParenthesis(index) && !IsWord(index, "NOT"))
                        break;
                }
            }
            return false;

            // MySQL の && (AND) と || (OR) か。ほかのデータベースの文字列の連結などでも、比較が 2 つ続かなければ検出しない。
            bool IsLogicalSymbol(int index)
                => IsDoubledSymbol(index, '&') || IsDoubledSymbol(index, '|');

            bool IsDoubledSymbol(int index, char symbol)
                => IsSymbol(index, symbol) && IsSymbol(index + 1, symbol) && FollowsWithoutSpace(index + 1);

            // 演算子の後に値を読めなければ、比較演算子とみなさない。 <-> や ->> など、比較演算子と同じ記号を含む演算子を除く。
            bool IsChainedComparison(int index)
                => TryReadExpression(ref index)
                    && TryReadOperator(ref index, out _) && TryReadExpression(ref index)
                    && TryReadOperator(ref index, out _) && TryReadExpression(ref index);

            // 値か、算術演算子でつないだ値 (A + B * 2 など)。 && と || は、 MySQL では AND と OR のため、その手前までとする。
            bool TryReadExpression(ref int index)
            {
                if (!TryReadValue(ref index))
                    return false;
                while (Is(index, SqlTokenKind.Other) && _commandText[_tokens[index].Start] is '+' or '-' or '*' or '/' or '%' or '&' or '|' or '^'
                    && !IsLogicalSymbol(index))
                {
                    index++;
                    if (!TryReadValue(ref index))
                        return false;
                }
                return true;
            }

            // リテラル、パラメーター、列、関数の呼び出し、括弧で囲んだ式、型を付けたリテラル (DATE '2020-01-01' など)。前に付けた符号を含む。
            bool TryReadValue(ref int index)
            {
                while (IsSymbol(index, '-') || IsSymbol(index, '+') || IsSymbol(index, '~'))
                    index++;
                if (IsOpenRoundParenthesis(index))
                {
                    SkipParentheses(ref index);
                    return true;
                }
                if (StartsWithOperatorSymbol(index)
                    || !(TryReadLiteral(ref index, out _) || TryReadParameter(ref index) || TryReadReference(ref index, out _))
                    || EndsWithOperatorSymbol(index - 1))
                    return false;
                // 関数の引数か、型を付けたリテラルの文字列。
                if (IsOpenRoundParenthesis(index))
                    SkipParentheses(ref index);
                else
                    TryReadStringLiteral(ref index, out _);
                return true;
            }

            // PostgreSQL の演算子の @ や # が、名前とつながった語か。
            // @ と # は名前にも使えるため、 <@F(A) は < と @F、 Tags@> は Tags@ と > に分かれる。
            bool StartsWithOperatorSymbol(int index)
            {
                if (!Is(index, SqlTokenKind.Word) || _tokens[index].Length < 2 || _commandText[_tokens[index].Start] != '@')
                    return false;
                // <@@p と <@$1 の @@p と @$1。また、パラメーターの直後には、関数の引数、 ARRAY の角かっこ、修飾名の . は来ない。
                // <@b (b は列) は、 A<@max の @max と区別できないため、値とみなす。
                return _commandText[_tokens[index].Start + 1] is '@' or '$'
                    || (index + 1 < _tokens.Count && _commandText[_tokens[index + 1].Start] is '(' or '[' or '.');
            }

            // T.Tags@> や :p@> のように複数の字句からなる値もあるため、値を読んだ後に、最後の字句で判定する。
            bool EndsWithOperatorSymbol(int index)
                => Is(index, SqlTokenKind.Word) && _commandText[_tokens[index].Start + _tokens[index].Length - 1] is '@' or '#';
        }
    }
}
#endif
