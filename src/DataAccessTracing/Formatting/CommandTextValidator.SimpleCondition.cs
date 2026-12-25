#if COMMAND_TEXT_VALIDATION
using System.Globalization;

namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // 数値 (符号と小数を含む) は decimal、文字列は引用符を含むテキスト、 TRUE / FALSE は bool として読む。
        // 修飾名の先頭の TRUE / FALSE (TRUE.A など) は、 TryReadReference と同じく識別子のためリテラルとしない。
        // リテラルでなければ、呼び出し側が続けて列などとして読めるよう、 index を進めない。
        private bool TryReadLiteral(ref int index, out object? value)
        {
            value = null;
            bool isNational = IsWord(index, "N");
            if (TryReadStringLiteral(ref index, out SqlToken literal))
            {
                // SQL Server では、 N のない文字列はデータベースのコードページに変換され、表せない文字が ? になる。
                // N'a' と 'a' は同じ値とみなすが、 N'あ' と 'あ' は等しいとは限らないため、 ASCII 以外の文字を含む場合は N を残して区別する。
                string text = _commandText.Substring(literal.Start, literal.Length);
                value = isNational && !IsAscii(text) ? "N" + text : text;
                return true;
            }
            if ((IsWord(index, "TRUE") || IsWord(index, "FALSE")) && !IsQualifierSeparator(index + 1))
            {
                value = IsWord(index++, "TRUE");
                return true;
            }

            int next = index;
            bool isNegative = IsSymbol(next, '-');
            if (isNegative || IsSymbol(next, '+'))
                next++;
            if (!IsDigits(next))
                return false;
            int start = _tokens[next].Start;
            int length = _tokens[next].Length;
            int digitCount = length;
            next++;
            if (IsSymbol(next, '.') && FollowsWithoutSpace(next) && IsDigits(next + 1) && FollowsWithoutSpace(next + 1))
            {
                int fractionLength = _tokens[next + 1].Length;
                length += 1 + fractionLength;
                digitCount += fractionLength;
                next += 2;
            }
            // decimal は 28 桁を超える数値を丸めることがあり、異なる数値を等しいとみなしてしまうため、リテラルとしない。
#if !NETFRAMEWORK
            if (digitCount > 28 || !decimal.TryParse(_commandText.AsSpan(start, length), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
#else
            if (digitCount > 28 || !decimal.TryParse(_commandText.Substring(start, length), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
#endif
                return false;
            index = next;
            value = isNegative ? -number : number;
            return true;
        }

        // 条件の後に演算子などが続く場合 (1 = 1 + A、 TRUE IS FALSE など) は、式の一部のため対象外とする。
        private bool IsConditionEnd(int index)
            => index >= _tokens.Count || _tokens[index].Kind is SqlTokenKind.CloseParenthesis or SqlTokenKind.Comma or SqlTokenKind.Semicolon
                || IsWord(index, "AND") || IsWord(index, "OR")
                || IsConditionClauseWord(index) || IsOtherClauseWord(index)
                || IsAnyWord(index, s_joinModifierWords);

        // 1 つの比較か IS NULL だけの条件 (A = 1、 (A >= @a)、 A IS NOT NULL など) を読む。
        private bool TryReadSimpleCondition(ref int index, out NormalizedCondition condition)
        {
            bool TryReadOperand(ref int position, out string? reference, out object? literal)
            {
                if (TryReadLiteral(ref position, out literal))
                {
                    reference = null;
                    return true;
                }
                return TryReadReference(ref position, out reference);
            }

            bool IsItemEnd(int position) => Is(position, SqlTokenKind.Comma) || Is(position, SqlTokenKind.CloseParenthesis);

            condition = default;
            int depth = SkipOpenRoundParentheses(ref index);

            // 条件は 3 つ以上の字句 (A = 1、 A IS NULL など) からなるため、 1 つか 2 つの字句で終わる項目 (IN のリストの 1、 N'a'、 -1 など) は条件ではない。
            // 長いリストで、要素ごとに値の文字列などを作らないよう、オペランドを読む前に除く。
            if (IsItemEnd(index + 1) || IsItemEnd(index + 2))
                return false;

            if (IsWord(index, "NOT") || !TryReadOperand(ref index, out var left, out var leftLiteral))
                return false;

            if (left is not null && IsWord(index, "IS"))
            {
                index++;
                bool isNotNull = IsWord(index, "NOT");
                if (isNotNull)
                    index++;
                if (!IsWord(index++, "NULL"))
                    return false;
                condition = new(left, isNotNull ? "IS NOT NULL" : "IS NULL");
            }
            else
            {
                if (!TryReadOperator(ref index, out var op) || !TryReadOperand(ref index, out var right, out var rightLiteral))
                    return false;
                if (op == "!=")
                    op = "<>";

                // 参照を左にそろえ、参照同士なら名前順に並べる。
                if (right is not null && (left is null || string.CompareOrdinal(left, right) > 0))
                {
                    op = op switch
                    {
                        "<" => ">",
                        ">" => "<",
                        "<=" => ">=",
                        ">=" => "<=",
                        _ => op,
                    };
                    condition = new(right, op, left, leftLiteral);
                }
                else if (left is not null)
                    condition = new(left, op, right, rightLiteral);
                else
                    return false;
            }

            // 括弧の中の一部だけを外側の条件として扱わない。
            return TrySkipCloseRoundParentheses(ref index, depth) && IsConditionEnd(index);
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
