#if COMMAND_TEXT_VALIDATION
using System.Globalization;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // 結合の種類を表す語。 ON 句の直後に次の結合が続く場合 (ON T.A = T.A LEFT JOIN ...) の条件の終わりとする。
        private static readonly string[] s_joinModifierWords = ["INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS", "NATURAL", "STRAIGHT_JOIN"];

        // 括弧と CASE の段ごとに、条件を書く句の中かと AND / OR を追いながら、条件の問題を位置の順に検出する。
        // 条件の始まり (WHERE / HAVING / ON / WHEN、 AND / OR) では常に真になる条件と同じもの同士の比較を判定し、
        // 段の中で AND と OR がそろえば混在を返し、段が終わってから条件同士を比べて、重複、矛盾、 OR で結んだ <> を判定する。
        private IEnumerable<CommandTextIssue> FindConditionProblems()
        {
            // 数値 (符号と小数を含む) は decimal、文字列は引用符を含むテキスト、 TRUE / FALSE は bool として読む。
            // 修飾名の先頭の TRUE / FALSE (TRUE.A など) は、 TryReadReference と同じく識別子のためリテラルとしない。
            bool TryReadLiteral(ref int index, out object? value)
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

                bool isNegative = IsSymbol(index, '-');
                if (isNegative || IsSymbol(index, '+'))
                    index++;
                if (!IsDigits(index))
                    return false;
                int start = _tokens[index].Start;
                int length = _tokens[index].Length;
                int digitCount = length;
                index++;
                if (IsSymbol(index, '.') && FollowsWithoutSpace(index) && IsDigits(index + 1) && FollowsWithoutSpace(index + 1))
                {
                    int fractionLength = _tokens[index + 1].Length;
                    length += 1 + fractionLength;
                    digitCount += fractionLength;
                    index += 2;
                }
                // decimal は 28 桁を超える数値を丸めることがあり、異なる数値を等しいとみなしてしまうため、リテラルとしない。
#if !NETFRAMEWORK
                if (digitCount > 28 || !decimal.TryParse(_commandText.AsSpan(start, length), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
#else
                if (digitCount > 28 || !decimal.TryParse(_commandText.Substring(start, length), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
#endif
                    return false;
                value = isNegative ? -number : number;
                return true;
            }

            bool TryReadOperator(ref int index, out string op)
            {
                op = "";
                if (!Is(index, SqlTokenKind.Other))
                    return false;
                char first = _commandText[_tokens[index].Start];
                index++;
                if (Is(index, SqlTokenKind.Other) && FollowsWithoutSpace(index)
                    && ToComparisonOperator(first, _commandText[_tokens[index].Start]) is { } twoCharOp)
                {
                    index++;
                    op = twoCharOp;
                    return true;
                }
                op = ToComparisonOperator(first) ?? "";
                return op.Length > 0;
            }

            // 条件の後に演算子などが続く場合 (1 = 1 + A、 TRUE IS FALSE など) は、式の一部のため対象外とする。
            bool IsConditionEnd(int index)
                => index >= _tokens.Count || _tokens[index].Kind is SqlTokenKind.CloseParenthesis or SqlTokenKind.Comma or SqlTokenKind.Semicolon
                    || IsWord(index, "AND") || IsWord(index, "OR")
                    || IsConditionClauseWord(index) || IsOtherClauseWord(index)
                    || IsAnyWord(index, s_joinModifierWords);

            // 文字列は照合順序によって比較の結果が変わるため ('a' = 'A' など)、同じ文字列同士の場合だけ比較できるものとする。
            // Oracle では '' が NULL になり '' = '' は真にならないが、そう書くこと自体が誤りのため検出する。
            // 真偽値は、真偽値の型を持つデータベース (PostgreSQL、 MySQL、 SQLite など) で FALSE < TRUE となるため、そのとおりに比較する。
            static int? Compare(object? left, object? right)
            {
                if (left is decimal leftNumber && right is decimal rightNumber)
                    return leftNumber.CompareTo(rightNumber);
                if (left is bool leftBoolean && right is bool rightBoolean)
                    return leftBoolean.CompareTo(rightBoolean);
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

            // 条件を囲む括弧は、閉じた後に続くもので判定する ((TRUE) IS FALSE は式の一部のため)。
            int SkipCloseRoundParentheses(int index, int parenthesisDepth)
            {
                for (; parenthesisDepth > 0 && IsCloseRoundParenthesis(index); parenthesisDepth--)
                    index++;
                return index;
            }

            // 常に真になる条件を読み、 index を条件の後 (条件を囲む括弧を閉じた後) に進める。
            bool TryReadAlwaysTrueCondition(ref int index, int parenthesisDepth)
            {
                int start = index;
                if (!(TryReadLiteral(ref index, out var left)
                    && TryReadOperator(ref index, out var op)
                    && TryReadLiteral(ref index, out var right)
                    && Compare(left, right) is int comparison
                    && Evaluate(comparison, op)))
                {
                    // TRUE もリテラルとして読むため、比較でなければ単独の TRUE として読み直す。
                    index = start;
                    if (!(TryReadLiteral(ref index, out var value) && value is true))
                        return false;
                }
                index = SkipCloseRoundParentheses(index, parenthesisDepth);
                return IsConditionEnd(index);
            }

            // 常に偽になる比較 (A <> A など) は、リテラルの 1 = 0 と同じく対象外とする。
            // 同じものの比較でも NULL の場合は真にならないため、 AlwaysTrueCondition とは別の理由とする。
            bool IsSelfComparison(int index, int parenthesisDepth)
                => TryReadReference(ref index, out var left)
                    && TryReadOperator(ref index, out var op)
                    && TryReadReference(ref index, out var right)
                    && left == right
                    && Evaluate(0, op)
                    && IsConditionEnd(SkipCloseRoundParentheses(index, parenthesisDepth));

            // ON TRUE や ON 1 = 1 のように結合の ON 句の条件全体が常に真の場合は、結合条件のない結合を書く慣用句のため対象外とする
            // (PostgreSQL の LEFT JOIN LATERAL (...) X ON TRUE は ON が必須の構文)。
            // MERGE の ON は、条件を書き忘れるとターゲットのすべての行が一致するため対象とする。
            bool IsWholeJoinCondition(int clauseIndex, int conditionEnd)
            {
                if (!IsWord(clauseIndex, "ON") || IsWord(conditionEnd, "AND") || IsWord(conditionEnd, "OR"))
                    return false;

                // ON を持たない結合 (CROSS JOIN、 NATURAL JOIN)。結合の種類 (NATURAL LEFT JOIN など) と結合ヒントは飛ばす。
                bool IsJoinWithoutOn(int joinIndex)
                {
                    for (int index = joinIndex - 1;
                        IsAnyWord(index, s_joinModifierWords) || IsAnyWord(index, s_joinHintWords);
                        index--)
                    {
                        if (IsWord(index, "CROSS") || IsWord(index, "NATURAL"))
                            return true;
                    }
                    return false;
                }

                // ON の前を同じ括弧の深さでさかのぼり、この ON に対応する JOIN があれば結合の ON とする。
                // 途中の ON は手前の JOIN に 1 つずつ対応させる (MERGE INTO T USING U JOIN V ON ... ON 1 = 1 の 2 つ目の ON は MERGE の ON)。
                // ON を持たない結合 (JOIN ... USING (...)、 CROSS JOIN、 NATURAL JOIN) は、 ON と対応させない。
                int pendingOnCount = 0;
                bool isAfterUsing = false;
                for (int index = clauseIndex - 1, depth = 0; index >= 0; index--)
                {
                    if (Is(index, SqlTokenKind.CloseParenthesis))
                    {
                        depth++;
                    }
                    else if (Is(index, SqlTokenKind.OpenParenthesis))
                    {
                        if (--depth < 0)
                            return false;
                    }
                    else if (Is(index, SqlTokenKind.Semicolon) || (depth == 0 && IsWord(index, "MERGE") && !IsMergeJoinHint(index)))
                    {
                        return false;
                    }
                    else if (depth > 0)
                    {
                        continue;
                    }
                    else if (IsWord(index, "ON"))
                    {
                        pendingOnCount++;
                    }
                    else if (IsWord(index, "USING"))
                    {
                        isAfterUsing = true;
                    }
                    // MySQL の STRAIGHT_JOIN も、 JOIN と同じく ON を書く結合。
                    else if (IsWord(index, "JOIN") || IsWord(index, "STRAIGHT_JOIN"))
                    {
                        if (isAfterUsing)
                            isAfterUsing = false;
                        else if (IsJoinWithoutOn(index))
                            continue;
                        else if (pendingOnCount == 0)
                            return true;
                        else
                            pendingOnCount--;
                    }
                }
                return false;
            }

            // 条件の始まりの字句 (WHERE / HAVING / ON / WHEN、 AND / OR) の直後の条件が、常に真になる条件か同じもの同士の比較かを判定する。
            CommandTextIssue? FindConstantCondition(int startIndex)
            {
                int condition = startIndex + 1;
                int parenthesisDepth = SkipOpenRoundParentheses(ref condition);
                int conditionEnd = condition;
                if (TryReadAlwaysTrueCondition(ref conditionEnd, parenthesisDepth))
                    return IsWholeJoinCondition(startIndex, conditionEnd) ? null : CommandTextIssue.AlwaysTrueCondition;
                return IsSelfComparison(condition, parenthesisDepth) ? CommandTextIssue.SelfComparison : null;
            }

            bool TryReadSimpleCondition(int startIndex, out NormalizedCondition condition)
            {
                bool TryReadOperand(ref int position, out string? reference, out object? literal)
                {
                    int next = position;
                    if (TryReadLiteral(ref next, out literal))
                    {
                        position = next;
                        reference = null;
                        return true;
                    }
                    return TryReadReference(ref position, out reference);
                }

                bool IsItemEnd(int position) => Is(position, SqlTokenKind.Comma) || Is(position, SqlTokenKind.CloseParenthesis);

                condition = default;
                int index = startIndex;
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

            Stack<ConditionLevel>? outer = null;
            var level = new ConditionLevel(isInCondition: false);
            for (int i = 0; i < _tokens.Count; i++)
            {
                // 後から AND と OR が混在することがあるため、条件同士の比較は段が終わってから行う。
                switch (_tokens[i].Kind)
                {
                    case SqlTokenKind.OpenParenthesis:
                        (outer ??= new()).Push(level);
                        level = new(level.IsInCondition);
                        if (!IsOpenRoundParenthesis(i) || !level.IsInCondition)
                            continue;
                        break;
                    case SqlTokenKind.Word when IsWord(i, "CASE"):
                        (outer ??= new()).Push(level);
                        level = new(isInCondition: false, isSimpleCase: !IsWord(i + 1, "WHEN"));
                        continue;
                    case SqlTokenKind.CloseParenthesis:
                    case SqlTokenKind.Word when IsWord(i, "END"):
                        foreach (var reason in level.FindProblems())
                            yield return reason;
                        level = outer is { Count: > 0 } ? outer.Pop() : new(isInCondition: false);
                        continue;
                    // 関数の引数などを区切るカンマの前後の条件は、互いに関係しないため、段を分ける (COALESCE(A <> 1 OR B, C OR A <> 2) など)。
                    // IN (1, 2, 3, ...) のような長いリストで、カンマごとに反復子を作らないよう、比べる条件のない段 (AND も OR もない段) は判定しない。
                    case SqlTokenKind.Comma when level.IsInCondition:
                        if (level.HasAnd || level.HasOr)
                        {
                            foreach (var reason in level.FindProblems())
                                yield return reason;
                        }
                        level = new(isInCondition: true, level.IsSimpleCase);
                        break;
                    case SqlTokenKind.Semicolon:
                        foreach (var reason in level.FindProblems())
                            yield return reason;
                        if (outer is not null)
                        {
                            foreach (var parent in outer)
                            {
                                foreach (var reason in parent.FindProblems())
                                    yield return reason;
                            }
                            outer.Clear();
                        }
                        level = new(isInCondition: false);
                        continue;
                    case SqlTokenKind.Word:
                        bool startsClause = IsConditionClauseWord(i);
                        if (startsClause || IsOtherClauseWord(i))
                        {
                            foreach (var reason in level.FindProblems())
                                yield return reason;
                            level = new(startsClause && !(level.IsSimpleCase && IsWord(i, "WHEN")), level.IsSimpleCase);
                            if (!level.IsInCondition)
                                continue;
                        }
                        else if (!level.IsInCondition)
                            continue;
                        else if (IsWord(i, "BETWEEN"))
                        {
                            level.IsInBetween = true;
                            continue;
                        }
                        // BETWEEN x AND y の AND は、論理演算子ではない。
                        // 括弧なしで AND と OR を混ぜた条件は、 AND が先に評価されるため、意図と違う条件になりやすい。
                        // AND と OR の混在は、段ごとに 1 回だけ返すよう、両方が初めてそろったときに返す。
                        else if (IsWord(i, "AND"))
                        {
                            if (level.IsInBetween)
                            {
                                level.IsInBetween = false;
                                continue;
                            }
                            if (!level.HasAnd && level.HasOr)
                                yield return CommandTextIssue.MixedAndOrWithoutParentheses;
                            level.HasAnd = true;
                        }
                        else if (IsWord(i, "OR"))
                        {
                            if (!level.HasOr && level.HasAnd)
                                yield return CommandTextIssue.MixedAndOrWithoutParentheses;
                            level.HasOr = true;
                        }
                        else
                            continue;
                        break;
                    default:
                        continue;
                }

                // break した字句 (条件を書く句の始まり、 AND / OR、条件の中の丸括弧とカンマ) の直後を、条件の始まりとして読む。
                // 常に真になる条件と同じもの同士の比較は、句の始まりと AND / OR の直後だけで判定する。
                // 丸括弧の中の条件は、外側の条件の始まりから括弧を外して判定済みで、カンマの直後は、条件ではなく値のことが多い (COALESCE(A, TRUE) など)。
                if (Is(i, SqlTokenKind.Word) && FindConstantCondition(i) is { } constantCondition)
                    yield return constantCondition;
                if (TryReadSimpleCondition(i + 1, out var condition))
                    (level.Conditions ??= []).Add(condition);
            }

            foreach (var reason in level.FindProblems())
                yield return reason;
            if (outer is not null)
            {
                foreach (var remaining in outer)
                {
                    foreach (var reason in remaining.FindProblems())
                        yield return reason;
                }
            }
        }
    }
}
#endif
