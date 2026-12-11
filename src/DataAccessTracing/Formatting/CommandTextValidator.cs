using System.Globalization;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Formatting
{
    // コマンドテキストの書き方の誤りを、字句 (SqlTokenizer) だけを見て検出する。構文解析はしない。
    // パラメーターの値によって結果が変わる条件 (@flag = 1 など) を検出しないよう、展開前のコマンドテキストを渡す。
    internal static class CommandTextValidator
    {
        // 条件の後に続いてよい語。条件の区切り (AND / OR) と、 WHERE 句の後に続く句の始まりだけとする。
        // それ以外の語 (IS、 COLLATE、 LIKE など) は条件の式の一部の可能性があるため、誤検出しないよう条件の終わりとみなさない。
        private static readonly string[] s_conditionEndWords =
            ["AND", "OR", "ORDER", "GROUP", "HAVING", "UNION", "INTERSECT", "EXCEPT", "MINUS", "LIMIT", "OFFSET", "FETCH", "FOR", "WINDOW", "RETURNING", "OPTION"];

        // WHERE の直後の条件 (括弧で囲んだものを含む) が意味のない条件であれば、その理由を返す。
        // - AlwaysTrueCondition: TRUE と、常に真になる数値同士・文字列同士のリテラルの比較 (1 = 1、 2 > 1、 'a' = 'a' など)
        // - SelfComparison: 同じ列やパラメーター同士の比較 (A = A、 T.A >= T.A、 @p = @p など)
        // 式 (1 + 1 = 2 など) や、 2 つ目以降の条件は対象外。
        internal static InvalidCommandTextReason? Validate(string commandText, ParameterBindingMode bindingMode)
        {
            // 多くのコマンドで字句に分けずに済むよう、 WHERE を含まなければすぐに返す。
            if (commandText.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase) < 0)
                return null;

            var allTokens = SqlTokenizer.Tokenize(commandText);

            // 方言によって字句の区切りが変わる場合は、文字列やコメントの中を条件と誤認しないよう検証しない。
            // 入れ子のコメント (/* /* */ */) は、 PostgreSQL や SQL Server では入れ子になるが、 MySQL や Oracle では最初の */ で終わる。
            for (int i = 0; i < allTokens.Count; i++)
            {
                var token = allTokens[i];
                if (SqlTokenizer.IsAmbiguousLiteral(commandText, allTokens, i))
                    return null;
                if (token.Kind == SqlTokenKind.Comment && commandText[token.Start] == '/'
                    && commandText.IndexOf("/*", token.Start + 2, token.Length - 2, StringComparison.Ordinal) >= 0)
                    return null;
            }

            // 空白とコメントは条件の判定に関係しないため除く。 <> や小数のように複数の字句からなるものは、位置が隣接しているかで判定する。
            var tokens = allTokens
                .Where(token => token.Kind is not (SqlTokenKind.Whitespace or SqlTokenKind.Comment))
                .ToList();

            string TextOf(int index) => commandText.Substring(tokens[index].Start, tokens[index].Length);

            bool Is(int index, SqlTokenKind kind) => index < tokens.Count && tokens[index].Kind == kind;

            bool IsWord(int index, string word)
                => Is(index, SqlTokenKind.Word) && tokens[index].Length == word.Length
                    && string.Compare(commandText, tokens[index].Start, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0;

            // Other は 1 文字ずつの字句になる。
            bool IsSymbol(int index, char symbol) => Is(index, SqlTokenKind.Other) && commandText[tokens[index].Start] == symbol;

            bool FollowsWithoutSpace(int index) => index < tokens.Count && tokens[index - 1].Start + tokens[index - 1].Length == tokens[index].Start;

            bool IsDigits(int index)
            {
                if (!Is(index, SqlTokenKind.Word))
                    return false;
                for (int position = tokens[index].Start; position < tokens[index].Start + tokens[index].Length; position++)
                {
                    if (commandText[position] is not (>= '0' and <= '9'))
                        return false;
                }
                return true;
            }

            // 数値 (符号と小数を含む) は decimal、文字列は引用符を含むテキストとして読む。
            bool TryReadLiteral(ref int index, out object? value)
            {
                value = null;
                if (Is(index, SqlTokenKind.Quoted) && commandText[tokens[index].Start] == '\'')
                {
                    value = TextOf(index++);
                    return true;
                }

                bool isNegative = IsSymbol(index, '-');
                if (isNegative || IsSymbol(index, '+'))
                    index++;
                if (!IsDigits(index))
                    return false;
                var digits = TextOf(index++);
                if (IsSymbol(index, '.') && FollowsWithoutSpace(index) && IsDigits(index + 1) && FollowsWithoutSpace(index + 1))
                {
                    digits += "." + TextOf(index + 1);
                    index += 2;
                }
                if (!decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
                    return false;
                value = isNegative ? -number : number;
                return true;
            }

            // 識別子 (A、 "A"、 [A] など。数値のリテラルを除く) か。 @p や $1 のパラメーターも語として含む。
            // 位置指定の ? は、同じ字面でも別々の値が割り当てられるため含まない (Other の字句のため識別子にならない)。
            bool IsIdentifier(int index)
                => (Is(index, SqlTokenKind.Word) && !IsDigits(index))
                    || (Is(index, SqlTokenKind.Quoted) && commandText[tokens[index].Start] is not ('\'' or '$'));

            // 列 (T.A のように . で区切ったものを含む) やパラメーターを、コマンドテキスト上の文字列として読む。
            // 同じものかどうかは文字列が一致するかで判定するため、大文字と小文字の違いや別名による違い (A と a、 T.A と A など) は同じとみなさない。
            bool TryReadReference(ref int index, out string reference)
            {
                reference = "";
                int first = index;
                if (IsSymbol(index, ':') && Is(index + 1, SqlTokenKind.Word) && FollowsWithoutSpace(index + 1))
                {
                    // OraclePositional では、同じ名前のプレースホルダーにも出てくる順に別の値が割り当てられるため対象外とする。
                    if (bindingMode == ParameterBindingMode.OraclePositional)
                        return false;
                    index += 2;
                }
                else
                {
                    if (!IsIdentifier(index++))
                        return false;
                    while (IsSymbol(index, '.') && FollowsWithoutSpace(index) && IsIdentifier(index + 1) && FollowsWithoutSpace(index + 1))
                        index += 2;
                }
                var last = tokens[index - 1];
                reference = commandText.Substring(tokens[first].Start, last.Start + last.Length - tokens[first].Start);
                return true;
            }

            bool TryReadOperator(ref int index, out string op)
            {
                op = "";
                if (!Is(index, SqlTokenKind.Other))
                    return false;
                op = TextOf(index++);
                if (Is(index, SqlTokenKind.Other) && FollowsWithoutSpace(index) && (op + TextOf(index)) is "<>" or "<=" or ">=" or "!=")
                    op += TextOf(index++);
                return op is "=" or "<>" or "!=" or "<" or ">" or "<=" or ">=";
            }

            // 文字列は照合順序によって比較の結果が変わるため ('a' = 'A' など)、同じ文字列同士の場合だけ比較できるものとする。
            // Oracle では '' が NULL になり '' = '' は真にならないが、そう書くこと自体が誤りのため検出する。
            static int? Compare(object? left, object? right)
            {
                if (left is decimal leftNumber && right is decimal rightNumber)
                    return leftNumber.CompareTo(rightNumber);
                return left is string && left.Equals(right) ? 0 : null;
            }

            static bool Evaluate(int comparison, string op) => op switch
            {
                "=" => comparison == 0,
                "<>" or "!=" => comparison != 0,
                "<" => comparison < 0,
                ">" => comparison > 0,
                "<=" => comparison <= 0,
                ">=" => comparison >= 0,
                _ => false,
            };

            // 条件の後に演算子などが続く場合 (1 = 1 + A、 TRUE IS FALSE など) は、式の一部のため対象外とする。
            // 条件を囲む括弧は、閉じた後に続くもので判定する ((TRUE) IS FALSE も式の一部のため)。
            bool IsConditionEnd(int index, int parenthesisDepth)
            {
                for (; parenthesisDepth > 0 && Is(index, SqlTokenKind.CloseParenthesis); parenthesisDepth--)
                    index++;
                return index >= tokens.Count || tokens[index].Kind is SqlTokenKind.CloseParenthesis or SqlTokenKind.Semicolon
                    || Array.Exists(s_conditionEndWords, word => IsWord(index, word));
            }

            bool IsAlwaysTrueCondition(int index, int parenthesisDepth)
            {
                if (IsWord(index, "TRUE"))
                    return IsConditionEnd(index + 1, parenthesisDepth);
                return TryReadLiteral(ref index, out var left)
                    && TryReadOperator(ref index, out var op)
                    && TryReadLiteral(ref index, out var right)
                    && Compare(left, right) is int comparison
                    && Evaluate(comparison, op)
                    && IsConditionEnd(index, parenthesisDepth);
            }

            // 常に偽になる比較 (A <> A など) は、リテラルの 1 = 0 と同じく対象外とする。
            // 同じものの比較でも NULL の場合は真にならないため、 AlwaysTrueCondition とは別の理由とする。
            bool IsSelfComparison(int index, int parenthesisDepth)
                => TryReadReference(ref index, out var left)
                    && TryReadOperator(ref index, out var op)
                    && TryReadReference(ref index, out var right)
                    && left == right
                    && Evaluate(0, op)
                    && IsConditionEnd(index, parenthesisDepth);

            for (int i = 0; i < tokens.Count; i++)
            {
                if (!IsWord(i, "WHERE"))
                    continue;
                int condition = i + 1;
                int parenthesisDepth = 0;
                while (Is(condition, SqlTokenKind.OpenParenthesis))
                {
                    condition++;
                    parenthesisDepth++;
                }
                if (IsAlwaysTrueCondition(condition, parenthesisDepth))
                    return InvalidCommandTextReason.AlwaysTrueCondition;
                if (IsSelfComparison(condition, parenthesisDepth))
                    return InvalidCommandTextReason.SelfComparison;
            }
            return null;
        }
    }
}
