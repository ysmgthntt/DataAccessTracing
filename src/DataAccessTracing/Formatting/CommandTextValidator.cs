using System.Globalization;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Formatting
{
    // コマンドテキストの書き方の誤りを、字句 (SqlTokenizer) だけを見て検出する。構文解析はしない。
    // パラメーターの値によって結果が変わる条件 (@flag = 1 など) を検出しないよう、展開前のコマンドテキストを渡す。
    internal static class CommandTextValidator
    {
        // 結合の種類を表す語。 ON 句の直後に次の結合が続く場合 (ON T.A = T.A LEFT JOIN ...) の条件の終わりとする。
        private static readonly string[] s_joinModifierWords = ["INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS", "NATURAL", "STRAIGHT_JOIN"];

        // 条件を書く句の始まりの語。
        private static readonly string[] s_conditionClauseWords = ["WHERE", "HAVING", "ON", "WHEN"];

        // 条件を書く句を終わらせる語。代入 (SET A = NULL や EXEC P @a = NULL など) や値の指定を、条件と誤認しないようにする。
        // ON DUPLICATE KEY UPDATE や ON CONFLICT ... DO UPDATE SET の ON も、続く UPDATE や DO で条件の外になる。
        private static readonly string[] s_otherClauseWords =
            ["SELECT", "FROM", "SET", "VALUES", "GROUP", "ORDER", "UNION", "INTERSECT", "EXCEPT", "MINUS", "LIMIT", "OFFSET", "FETCH", "FOR", "WINDOW",
             "RETURNING", "OPTION", "THEN", "ELSE", "UPDATE", "INSERT", "DELETE", "MERGE", "INTO", "USING", "JOIN", "APPLY", "DO", "EXEC", "EXECUTE", "CALL", "DECLARE"];

        // 文の始まりの語。 SQL Server ではセミコロンなしで文を続けられるため、 UPDATE / DELETE の文の終わりの判定に使う。
        // WITH はテーブルヒント (UPDATE T WITH (ROWLOCK) ...) と区別できないため含めない。
        private static readonly string[] s_statementStartWords = ["SELECT", "INSERT", "UPDATE", "DELETE", "MERGE"];

        // SQL Server の結合ヒント (LEFT HASH JOIN など)。
        private static readonly string[] s_joinHintWords = ["LOOP", "HASH", "MERGE", "REMOTE"];

        // UPDATE の SET 句を終わらせる語。 UPDATE と OUTPUT は別に処理する (OUTPUT は列名 SET Output = 1 ... と区別するため)。
        private static readonly string[] s_setClauseEndWords = ["WHERE", "FROM", "WHEN", "RETURNING", "SELECT", "INSERT", "DELETE", "MERGE"];

        // ORDER BY / GROUP BY 句を終わらせる語。ウィンドウフレームの始まりも含む。
        private static readonly string[] s_orderOrGroupByEndWords =
        [
            "HAVING", "ORDER", "WINDOW", "QUALIFY", "UNION", "INTERSECT", "EXCEPT", "MINUS", "LIMIT", "OFFSET", "FETCH", "FOR", "OPTION",
            "RETURNING", "INTO", "WITH", "ROWS", "RANGE", "GROUPS", "SELECT", "INSERT", "UPDATE", "DELETE", "MERGE", "EXEC", "EXECUTE"
        ];

        // いずれかの検出に必要な語。どれも含まないコマンド (INSERT や単純な SELECT など) は、字句に分けずに済ませる。
        // NULL と AND は、条件を書く句か UPDATE の中でしか検出につながらないため含めない。
        private static readonly string[] s_requiredWords = ["WHERE", "HAVING", "ON", "WHEN", "UPDATE", "DELETE", "ORDER", "GROUP"];

        // コマンドテキストの書き方の誤りの理由を、見つけた順に返す (同じ理由を複数回返すこともある)。
        // 遅延評価のため、呼び出し側が通知する理由を見つけて列挙をやめれば、残りの検査は行わない。
        // ValidationSuppressedCommandTextHashes などで抑止された理由の後も、続けて別の理由を検査できるようにするため。
        // - AlwaysTrueCondition: 条件を書く句 (WHERE / HAVING / ON / WHEN) の中の、 TRUE と常に真になる数値同士・文字列同士のリテラルの比較 (1 = 1、 2 > 1、 'a' = 'a' など)
        // - SelfComparison: 条件を書く句の中の、同じ列やパラメーター同士の比較 (A = A、 T.A >= T.A、 @p = @p など)
        // - NullComparison: 条件を書く句の中の、比較演算子による NULL との比較 (A = NULL、 A <> NULL など)、 CASE の WHEN NULL、 IN / NOT IN のリスト内の NULL
        // - MissingWhereClause: WHERE のない UPDATE / DELETE (UPDATE T SET A = 1、 DELETE FROM T など)
        // - MixedAndOr: 条件を書く句の中の、括弧なしで AND と OR を混ぜた条件 (A = 1 AND B = 2 OR C = 3 など)
        // - AndInSetClause: UPDATE 文の SET 句の中の、括弧の外の AND (UPDATE T SET A = 1 AND B = 2 など)
        // - DuplicateColumnInSetClause: UPDATE 文の SET 句の中の、同じ列への複数回の代入 (UPDATE T SET A = 1, A = 2 など)
        // - StringLiteralInOrderOrGroupBy: ORDER BY / GROUP BY 句の単独の文字列リテラル (ORDER BY 'CreatedAt' DESC など)
        // - DuplicateCondition: 同じ段での条件の重複 (A = 1 OR A = 1 など)
        // - ContradictoryCondition: 同じ段で AND で結んだ条件の矛盾 (A = 1 AND A = 2 など)
        // AlwaysTrueCondition と SelfComparison の判定では、式 (1 + 1 = 2 など) や NOT の直後の条件、単純 CASE の WHEN 句は対象外。
        // 結合の ON 句の条件全体が常に真の場合 (JOIN ... ON TRUE、 JOIN ... ON 1 = 1) は、 AlwaysTrueCondition の対象外 (MERGE の ON は対象)。
        internal static IEnumerable<ProblematicCommandTextReason> Validate(string commandText, ParameterBindingMode bindingMode)
        {
            if (!Array.Exists(s_requiredWords, word => commandText.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0))
                yield break;

            var allTokens = SqlTokenizer.Tokenize(commandText);

            // 方言によって字句の区切りが変わる場合は、文字列やコメントの中を条件と誤認しないよう検証しない。
            // 入れ子のコメント (/* /* */ */) は、 PostgreSQL や SQL Server では入れ子になるが、 MySQL や Oracle では最初の */ で終わる。
            // 単独の # は MySQL では行末までのコメントになる (PostgreSQL では演算子)。 #T (SQL Server の一時テーブル) は 1 つの語になるため該当しない。
            for (int i = 0; i < allTokens.Count; i++)
            {
                var token = allTokens[i];
                if (SqlTokenizer.IsAmbiguousLiteral(commandText, allTokens, i))
                    yield break;
                if (token.Kind == SqlTokenKind.Comment && commandText[token.Start] == '/'
                    && commandText.IndexOf("/*", token.Start + 2, token.Length - 2, StringComparison.Ordinal) >= 0)
                    yield break;
                if (token.Kind == SqlTokenKind.Word && token.Length == 1 && commandText[token.Start] == '#')
                    yield break;
            }

            // 空白とコメントは条件の判定に関係しないため除く。 <> や小数のように複数の字句からなるものは、位置が隣接しているかで判定する。
            var tokens = allTokens
                .Where(token => token.Kind is not (SqlTokenKind.Whitespace or SqlTokenKind.Comment))
                .ToList();

            string TextOf(int index) => commandText.Substring(tokens[index].Start, tokens[index].Length);

            bool Is(int index, SqlTokenKind kind) => index >= 0 && index < tokens.Count && tokens[index].Kind == kind;

            // : の直後の語 (:and、 :end、 :null など) は名前付きパラメーターの名前のため、キーワードとみなさない。
            bool IsWord(int index, string word)
                => Is(index, SqlTokenKind.Word) && tokens[index].Length == word.Length
                    && string.Compare(commandText, tokens[index].Start, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0
                    && !(IsSymbol(index - 1, ':') && FollowsWithoutSpace(index));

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
            // NULL は識別子ではないため含まない (NULL = NULL は NullComparison とする)。
            bool IsIdentifier(int index)
                => (Is(index, SqlTokenKind.Word) && !IsDigits(index) && !IsWord(index, "NULL"))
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

            // 丸括弧か。 ARRAY[...] の角かっこも括弧の字句になるため、文字で区別する。
            bool IsOpenRoundParenthesis(int index) => Is(index, SqlTokenKind.OpenParenthesis) && commandText[tokens[index].Start] == '(';

            bool IsCloseRoundParenthesis(int index) => Is(index, SqlTokenKind.CloseParenthesis) && commandText[tokens[index].Start] == ')';

            bool IsConditionClauseWord(int index) => Array.Exists(s_conditionClauseWords, word => IsWord(index, word));

            // IS [NOT] DISTINCT FROM の FROM は、句の始まりではなく比較演算子の一部。
            bool IsOtherClauseWord(int index)
                => Array.Exists(s_otherClauseWords, word => IsWord(index, word)) && !(IsWord(index, "FROM") && IsWord(index - 1, "DISTINCT"));

            // 条件を囲む括弧は、閉じた後に続くもので判定する ((TRUE) IS FALSE は式の一部のため)。
            int SkipCloseRoundParentheses(int index, int parenthesisDepth)
            {
                for (; parenthesisDepth > 0 && IsCloseRoundParenthesis(index); parenthesisDepth--)
                    index++;
                return index;
            }

            // 条件の後に演算子などが続く場合 (1 = 1 + A、 TRUE IS FALSE など) は、式の一部のため対象外とする。
            bool IsConditionEnd(int index)
                => index >= tokens.Count || tokens[index].Kind is SqlTokenKind.CloseParenthesis or SqlTokenKind.Semicolon
                    || IsWord(index, "AND") || IsWord(index, "OR")
                    || IsConditionClauseWord(index) || IsOtherClauseWord(index)
                    || Array.Exists(s_joinModifierWords, word => IsWord(index, word));

            // 常に真になる条件を読み、 index を条件の後 (条件を囲む括弧を閉じた後) に進める。
            bool TryReadAlwaysTrueCondition(ref int index, int parenthesisDepth)
            {
                if (IsWord(index, "TRUE"))
                {
                    index++;
                }
                else if (!(TryReadLiteral(ref index, out var left)
                    && TryReadOperator(ref index, out var op)
                    && TryReadLiteral(ref index, out var right)
                    && Compare(left, right) is int comparison
                    && Evaluate(comparison, op)))
                {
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

            // 括弧と CASE の外側で、条件を書く句の中だったかなどを保存しながら、条件の始まり (WHERE / HAVING / ON / WHEN、 AND / OR) を検査する。
            IEnumerable<ProblematicCommandTextReason> FindConstantConditions()
            {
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
                            Array.Exists(s_joinModifierWords, word => IsWord(index, word)) || Array.Exists(s_joinHintWords, word => IsWord(index, word));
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
                        else if (Is(index, SqlTokenKind.Semicolon) || (depth == 0 && IsWord(index, "MERGE") && !IsWord(index + 1, "JOIN")))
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

                var outer = new Stack<ConditionLevel>();
                var level = new ConditionLevel(isInCondition: false);
                for (int i = 0; i < tokens.Count; i++)
                {
                    switch (tokens[i].Kind)
                    {
                        case SqlTokenKind.OpenParenthesis:
                            outer.Push(level);
                            level = new ConditionLevel(level.IsInCondition);
                            break;
                        case SqlTokenKind.CloseParenthesis when outer.Count > 0:
                            level = outer.Pop();
                            break;
                        case SqlTokenKind.Semicolon:
                            outer.Clear();
                            level = new ConditionLevel(isInCondition: false);
                            break;
                        case SqlTokenKind.Word:
                            bool checkCondition = false;
                            if (IsWord(i, "CASE"))
                            {
                                outer.Push(level);
                                level = new ConditionLevel(isInCondition: false, isSimpleCase: !IsWord(i + 1, "WHEN"));
                            }
                            else if (IsWord(i, "END"))
                            {
                                if (outer.Count > 0)
                                    level = outer.Pop();
                            }
                            else if (IsConditionClauseWord(i))
                            {
                                if (!(IsWord(i, "WHEN") && level.IsSimpleCase))
                                {
                                    level = new ConditionLevel(isInCondition: true, level.IsSimpleCase);
                                    checkCondition = true;
                                }
                            }
                            else if (IsOtherClauseWord(i))
                            {
                                level = new ConditionLevel(isInCondition: false, level.IsSimpleCase);
                            }
                            else if (IsWord(i, "BETWEEN"))
                            {
                                level.IsInBetween = true;
                            }
                            else if (IsWord(i, "AND"))
                            {
                                if (level.IsInBetween)
                                    level.IsInBetween = false;
                                else if (level.IsInCondition)
                                    checkCondition = true;
                            }
                            else if (IsWord(i, "OR"))
                            {
                                if (level.IsInCondition)
                                    checkCondition = true;
                            }

                            if (checkCondition)
                            {
                                int condition = i + 1;
                                int parenthesisDepth = 0;
                                while (IsOpenRoundParenthesis(condition))
                                {
                                    condition++;
                                    parenthesisDepth++;
                                }
                                int conditionEnd = condition;
                                if (TryReadAlwaysTrueCondition(ref conditionEnd, parenthesisDepth))
                                {
                                    if (!IsWholeJoinCondition(i, conditionEnd))
                                        yield return ProblematicCommandTextReason.AlwaysTrueCondition;
                                }
                                else if (IsSelfComparison(condition, parenthesisDepth))
                                    yield return ProblematicCommandTextReason.SelfComparison;
                            }
                            break;
                    }
                }
            }

            foreach (var reason in FindConstantConditions())
                yield return reason;

            // 比較演算子で NULL と比較する条件、 CASE の WHEN NULL、 IN / NOT IN のリスト内の NULL は、 IS NULL / IS NOT NULL の書き間違い。比較の結果は UNKNOWN になり、真にならない。
            bool HasNullComparison()
            {
                // NULL (または NULL を囲む括弧) の直前 (direction が -1) または直後 (1) に、比較演算子があるか。
                // 記号の並び全体で判定し、 <=> (MySQL の NULL 安全な等価比較) や := (代入) の一部は比較演算子とみなさない。
                bool IsNextToComparisonOperator(int index, int direction)
                {
                    int position = index + direction;
                    if (!Is(position, SqlTokenKind.Other))
                        return false;
                    var op = TextOf(position);
                    for (int next = position + direction; Is(next, SqlTokenKind.Other) && FollowsWithoutSpace(Math.Max(position, next)); position = next, next += direction)
                        op = direction < 0 ? TextOf(next) + op : op + TextOf(next);
                    return op is "=" or "<>" or "!=" or "<" or ">" or "<=" or ">=";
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
                var outer = new Stack<NullComparisonLevel>();
                var level = NullComparisonLevel.Outside;
                for (int i = 0; i < tokens.Count; i++)
                {
                    switch (tokens[i].Kind)
                    {
                        case SqlTokenKind.OpenParenthesis:
                            outer.Push(level);
                            int whenDepth = Deepen(level.WhenParenthesisDepth);
                            int inListDepth = level.IsInCondition && IsOpenRoundParenthesis(i) && IsWord(i - 1, "IN")
                                ? 0
                                : Deepen(level.InListParenthesisDepth);
                            level = new NullComparisonLevel(level.IsInCondition, whenDepth, inListDepth);
                            break;
                        case SqlTokenKind.CloseParenthesis when outer.Count > 0:
                            level = outer.Pop();
                            break;
                        case SqlTokenKind.Semicolon:
                            outer.Clear();
                            level = NullComparisonLevel.Outside;
                            break;
                        case SqlTokenKind.Word:
                            if (IsWord(i, "CASE"))
                            {
                                outer.Push(level);
                                level = NullComparisonLevel.Outside;
                            }
                            else if (IsWord(i, "END"))
                            {
                                if (outer.Count > 0)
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

            if (HasNullComparison())
                yield return ProblematicCommandTextReason.NullComparison;

            // WHERE のない UPDATE / DELETE は、すべての行が対象になる可能性がある。
            bool HasUpdateOrDeleteWithoutWhere()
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
                // 外部結合 (LEFT / RIGHT / FULL [OUTER] JOIN) の ON は、結合されない側の行も残すため絞り込みとみなさない。
                // 副問い合わせの中の WHERE (SET A = (SELECT ... WHERE ...)) は、 UPDATE / DELETE の対象を絞り込まない。
                bool HasFilter(int index)
                {
                    // MERGE は結合ヒント (LEFT MERGE JOIN) の場合を除く。
                    bool IsStatementEnd(int index)
                        => Is(index, SqlTokenKind.Semicolon)
                            || (Array.Exists(s_statementStartWords, word => IsWord(index, word)) && !IsWord(index + 1, "JOIN"));

                    // JOIN の前の語から外部結合か。 SQL Server の結合ヒント (LEFT HASH JOIN、 LEFT OUTER MERGE JOIN など) は飛ばす。
                    bool IsOuterJoin(int index)
                    {
                        if (Array.Exists(s_joinHintWords, word => IsWord(index, word)))
                            index--;
                        return IsWord(index, "LEFT") || IsWord(index, "RIGHT") || IsWord(index, "FULL") || IsWord(index, "OUTER");
                    }

                    bool isOuterJoin = false;
                    for (int depth = 0; index < tokens.Count && depth >= 0 && !(depth == 0 && IsStatementEnd(index)); index++)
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
                for (int i = 0; i < tokens.Count; i++)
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
                    // SQL Server の UPDATE STATISTICS は、統計情報の更新で行の更新ではない。
                    else if (IsStatementVerb(i, statementStart, parenthesisDepth) && !IsWord(i + 1, "STATISTICS") && !HasFilter(i + 1))
                    {
                        return true;
                    }
                }
                return false;
            }

            if (HasUpdateOrDeleteWithoutWhere())
                yield return ProblematicCommandTextReason.MissingWhereClause;

            // 括弧なしで AND と OR を混ぜた条件は、 AND が先に評価されるため、意図と違う条件になりやすい。
            bool HasMixedAndOr()
            {
                // 括弧と CASE の段ごとに、 AND と OR を数える。外側の段の状態は、閉じるまで outer に保存する。
                // 条件を書く句の範囲は HasNullComparison と同じとし、句が変わると数え直す。
                var outer = new Stack<LogicalOperatorLevel>();
                var level = new LogicalOperatorLevel(isInCondition: false);
                for (int i = 0; i < tokens.Count; i++)
                {
                    switch (tokens[i].Kind)
                    {
                        case SqlTokenKind.OpenParenthesis:
                            outer.Push(level);
                            level = new LogicalOperatorLevel(level.IsInCondition);
                            break;
                        case SqlTokenKind.CloseParenthesis when outer.Count > 0:
                            level = outer.Pop();
                            break;
                        case SqlTokenKind.Semicolon:
                            outer.Clear();
                            level = new LogicalOperatorLevel(isInCondition: false);
                            break;
                        case SqlTokenKind.Word:
                            if (IsWord(i, "CASE"))
                            {
                                outer.Push(level);
                                level = new LogicalOperatorLevel(isInCondition: false);
                            }
                            else if (IsWord(i, "END"))
                            {
                                if (outer.Count > 0)
                                    level = outer.Pop();
                            }
                            else if (IsConditionClauseWord(i))
                            {
                                level = new LogicalOperatorLevel(isInCondition: true);
                            }
                            else if (IsOtherClauseWord(i))
                            {
                                level = new LogicalOperatorLevel(isInCondition: false);
                            }
                            else if (IsWord(i, "BETWEEN"))
                            {
                                level.IsInBetween = true;
                            }
                            // BETWEEN x AND y の AND は、論理演算子ではない。
                            else if (IsWord(i, "AND"))
                            {
                                if (level.IsInBetween)
                                    level.IsInBetween = false;
                                else
                                    level.HasAnd = true;
                            }
                            else if (IsWord(i, "OR"))
                            {
                                level.HasOr = true;
                            }

                            if (level.IsInCondition && level.HasAnd && level.HasOr)
                                return true;
                            break;
                    }
                }
                return false;
            }

            if (HasMixedAndOr())
                yield return ProblematicCommandTextReason.MixedAndOr;

            // UPDATE 文の SET 句の中の、括弧の外の AND と、同じ列への複数回の代入を検出する。
            IEnumerable<ProblematicCommandTextReason> FindSetClauseProblems()
            {
                // ON DUPLICATE KEY UPDATE は先に判定済みのため、 KEY の直後の UPDATE (FOR NO KEY UPDATE) も除外できる。
                bool IsNonRowUpdate(int index)
                    => Is(index - 1, SqlTokenKind.Comma)
                        || IsWord(index - 1, "ON")
                        || IsWord(index - 1, "FOR")
                        || IsWord(index - 1, "KEY")
                        || IsWord(index - 1, "OF")
                        || IsWord(index - 1, "AFTER")
                        || IsWord(index - 1, "BEFORE")
                        || IsWord(index - 1, "GRANT")
                        || IsWord(index - 1, "REVOKE")
                        || IsWord(index - 1, "DENY")
                        || IsWord(index + 1, "STATISTICS")
                        || IsWord(index + 1, "AS");

                bool IsOnDuplicateKeyUpdate(int index)
                    => IsWord(index - 1, "KEY") && IsWord(index - 2, "DUPLICATE") && IsWord(index - 3, "ON");

                // IS [NOT] DISTINCT FROM の FROM と、結合ヒントの MERGE (LEFT MERGE JOIN) は、 SET 句の終わりではない。
                bool IsSetClauseEndWord(int index)
                    => Array.Exists(s_setClauseEndWords, word => IsWord(index, word))
                        && !(IsWord(index, "FROM") && IsWord(index - 1, "DISTINCT"))
                        && !(IsWord(index, "MERGE") && IsWord(index + 1, "JOIN"));

                // 代入演算子 (=、または SQL Server の複合代入 += -= *= /= %= &= ^= |=) か。
                // == や => の一部は代入演算子とみなさない。
                bool IsAssignmentOperator(int index)
                    => (IsSymbol(index, '=')
                            && !(Is(index + 1, SqlTokenKind.Other) && FollowsWithoutSpace(index + 1) && commandText[tokens[index + 1].Start] is '=' or '>'))
                        || (Is(index, SqlTokenKind.Other)
                            && commandText[tokens[index].Start] is '+' or '-' or '*' or '/' or '%' or '&' or '^' or '|'
                            && IsSymbol(index + 1, '=')
                            && FollowsWithoutSpace(index + 1));

                // 代入先の列名 (T.A や T.[A] を含む) を読む。 @x や $1 のような変数・パラメーターは除く。
                bool TryReadColumnReference(ref int index, out string column)
                {
                    column = "";
                    int first = index;
                    if (!IsIdentifier(index) || commandText[tokens[index].Start] is '@' or '$')
                        return false;
                    index++;
                    while (IsSymbol(index, '.') && FollowsWithoutSpace(index) && IsIdentifier(index + 1) && FollowsWithoutSpace(index + 1))
                        index += 2;
                    var last = tokens[index - 1];
                    column = commandText.Substring(tokens[first].Start, last.Start + last.Length - tokens[first].Start);
                    return true;
                }

                // 直後に代入演算子が続く列名だけを対象とする (配列要素 Arr[1] = ... や UDT メソッド XmlCol.modify(...) を除外するため)。
                bool TryReadAssignedColumn(ref int index, out string column)
                {
                    int next = index;
                    if (TryReadColumnReference(ref next, out column) && IsAssignmentOperator(next))
                    {
                        index = next - 1;
                        return true;
                    }
                    return false;
                }

                // 代入先の列名を読み進めて登録し、すでに同じ列名が登録済みかを返す。
                bool TryReadDuplicateAssignedColumn(SetClauseLevel target, ref int index)
                    => TryReadAssignedColumn(ref index, out var column) && !target.TryAddAssignedColumn(column);

                // 複数列への同時代入 (SET (A, B) = (1, 2)) の左辺の列一覧を読む。
                bool TryReadColumnTuple(int openIndex, out List<string> columns, out int closeIndex)
                {
                    columns = [];
                    closeIndex = openIndex;
                    int index = openIndex + 1;
                    while (true)
                    {
                        if (!TryReadColumnReference(ref index, out var column))
                            return false;
                        columns.Add(column);
                        if (Is(index, SqlTokenKind.Comma))
                        {
                            index++;
                            continue;
                        }
                        if (IsCloseRoundParenthesis(index) && IsAssignmentOperator(index + 1))
                        {
                            closeIndex = index;
                            return true;
                        }
                        return false;
                    }
                }

                var outer = new Stack<SetClauseLevel>();
                var level = new SetClauseLevel();
                for (int i = 0; i < tokens.Count; i++)
                {
                    switch (tokens[i].Kind)
                    {
                        case SqlTokenKind.OpenParenthesis:
                            if (i == level.ColumnIndex && IsOpenRoundParenthesis(i)
                                && TryReadColumnTuple(i, out var tupleColumns, out int closeIndex))
                            {
                                foreach (var column in tupleColumns)
                                {
                                    if (!level.TryAddAssignedColumn(column))
                                        yield return ProblematicCommandTextReason.DuplicateColumnInSetClause;
                                }
                                i = closeIndex;
                            }
                            else
                            {
                                outer.Push(level);
                                level = new SetClauseLevel();
                            }
                            break;
                        case SqlTokenKind.CloseParenthesis when outer.Count > 0:
                            level = outer.Pop();
                            break;
                        case SqlTokenKind.Semicolon:
                            outer.Clear();
                            level = new SetClauseLevel();
                            break;
                        case SqlTokenKind.Comma:
                            if (level.IsInSet)
                                level.ColumnIndex = i + 1;
                            break;
                        case SqlTokenKind.Word:
                            if (IsWord(i, "CASE"))
                            {
                                outer.Push(level);
                                level = new SetClauseLevel();
                            }
                            else if (IsWord(i, "END"))
                            {
                                if (outer.Count > 0)
                                    level = outer.Pop();
                            }
                            else if (IsWord(i, "UPDATE"))
                            {
                                if (IsOnDuplicateKeyUpdate(i))
                                    level = new SetClauseLevel(isInSet: true, columnIndex: i + 1);
                                else if (!IsNonRowUpdate(i))
                                    level = new SetClauseLevel(isInUpdate: true);
                            }
                            else if (IsWord(i, "SET"))
                            {
                                if (level.IsInUpdate)
                                    level = new SetClauseLevel(isInSet: true, columnIndex: i + 1);
                            }
                            else if (IsSetClauseEndWord(i) || (level.IsInSet && i != level.ColumnIndex && !Is(i - 1, SqlTokenKind.Other) && IsWord(i, "OUTPUT")))
                            {
                                level = new SetClauseLevel();
                            }
                            else if (IsWord(i, "BETWEEN"))
                            {
                                if (level.IsInSet)
                                    level.IsInBetween = true;
                            }
                            else if (IsWord(i, "AND"))
                            {
                                if (level.IsInSet)
                                {
                                    if (level.IsInBetween)
                                        level.IsInBetween = false;
                                    else
                                        yield return ProblematicCommandTextReason.AndInSetClause;
                                }
                            }
                            else if (i == level.ColumnIndex && TryReadDuplicateAssignedColumn(level, ref i))
                            {
                                yield return ProblematicCommandTextReason.DuplicateColumnInSetClause;
                            }
                            break;
                        case SqlTokenKind.Quoted:
                            if (i == level.ColumnIndex && TryReadDuplicateAssignedColumn(level, ref i))
                                yield return ProblematicCommandTextReason.DuplicateColumnInSetClause;
                            break;
                    }
                }
            }

            foreach (var reason in FindSetClauseProblems())
                yield return reason;

            // ORDER BY / GROUP BY 句に単独の文字列リテラルがあるかを調べる。
            bool HasStringLiteralInOrderOrGroupBy()
            {
                bool IsOrderOrGroupByItemEnd(int index)
                    => index >= tokens.Count
                        || tokens[index].Kind is SqlTokenKind.Comma or SqlTokenKind.CloseParenthesis or SqlTokenKind.Semicolon
                        || IsWord(index, "ASC") || IsWord(index, "DESC") || IsWord(index, "NULLS") || IsWord(index, "COLLATE")
                        || Array.Exists(s_orderOrGroupByEndWords, word => IsWord(index, word));

                bool IsStandaloneStringLiteralItem(int index)
                {
                    int depth = 0;
                    while (IsOpenRoundParenthesis(index))
                    {
                        depth++;
                        index++;
                    }
                    if (!Is(index, SqlTokenKind.Quoted) || commandText[tokens[index].Start] != '\'')
                        return false;

                    index++;
                    for (; depth > 0; depth--)
                    {
                        if (!IsCloseRoundParenthesis(index))
                            return false;
                        index++;
                    }
                    return IsOrderOrGroupByItemEnd(index);
                }

                var outer = new Stack<OrderOrGroupByLevel>();
                var level = new OrderOrGroupByLevel();
                for (int i = 0; i < tokens.Count; i++)
                {
                    switch (tokens[i].Kind)
                    {
                        case SqlTokenKind.OpenParenthesis:
                            if (i == level.ItemIndex && IsStandaloneStringLiteralItem(i))
                                return true;
                            outer.Push(level);
                            level = new OrderOrGroupByLevel();
                            break;
                        case SqlTokenKind.CloseParenthesis when outer.Count > 0:
                            level = outer.Pop();
                            break;
                        case SqlTokenKind.Semicolon:
                            outer.Clear();
                            level = new OrderOrGroupByLevel();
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
                                outer.Push(level);
                                level = new OrderOrGroupByLevel();
                            }
                            else if (IsWord(i, "END"))
                            {
                                if (outer.Count > 0)
                                    level = outer.Pop();
                            }
                            else if (IsWord(i, "BY") && (IsWord(i - 1, "ORDER") || IsWord(i - 1, "GROUP")))
                            {
                                int itemIndex = IsWord(i - 1, "GROUP") && (IsWord(i + 1, "ALL") || IsWord(i + 1, "DISTINCT")) ? i + 2 : i + 1;
                                level = new OrderOrGroupByLevel(isInClause: true, itemIndex: itemIndex);
                            }
                            else if (level.IsInClause && i != level.ItemIndex && !IsSymbol(i - 1, '.') && Array.Exists(s_orderOrGroupByEndWords, word => IsWord(i, word)))
                            {
                                level = new OrderOrGroupByLevel();
                            }
                            break;
                    }
                }
                return false;
            }

            if (HasStringLiteralInOrderOrGroupBy())
                yield return ProblematicCommandTextReason.StringLiteralInOrderOrGroupBy;

            // 同じ段で AND だけ、または OR だけで結んだ条件の重複と、AND で結んだ条件の矛盾を検出する。
            IEnumerable<ProblematicCommandTextReason> FindDuplicateOrContradictoryConditions()
            {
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

                    condition = default;
                    int index = startIndex;
                    int depth = 0;
                    while (IsOpenRoundParenthesis(index))
                    {
                        index++;
                        depth++;
                    }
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
                    for (; depth > 0; depth--)
                    {
                        if (!IsCloseRoundParenthesis(index))
                            return false;
                        index++;
                    }
                    return IsConditionEnd(index);
                }

                static IEnumerable<ProblematicCommandTextReason> EvaluateLevel(ConditionComparisonLevel target)
                {
                    // AND と OR が混在する段 (MixedAndOr で検出する) と、どちらもない段は対象外とする。
                    if (!target.IsInCondition || target.Conditions is not { Count: >= 2 } conditions || target.HasAnd == target.HasOr)
                        yield break;

                    bool duplicate = false;
                    bool contradiction = false;
                    for (int i = 0; i < conditions.Count; i++)
                    {
                        var first = conditions[i];
                        for (int j = i + 1; j < conditions.Count; j++)
                        {
                            var second = conditions[j];
                            if (first.Left != second.Left)
                                continue;

                            if (first.Right == second.Right && Equals(first.Literal, second.Literal))
                            {
                                duplicate |= first.Operator == second.Operator;
                                contradiction |= target.HasAnd && Conflicts(first.Operator, second.Operator);
                            }
                            else if (target.HasAnd && first.Operator == "=" && second.Operator == "=")
                            {
                                contradiction |= first.Literal switch
                                {
                                    decimal x when second.Literal is decimal y => x != y,
                                    string x when second.Literal is string y => AreDifferentStrings(x, y),
                                    _ => false,
                                };
                            }
                        }
                    }
                    if (duplicate)
                        yield return ProblematicCommandTextReason.DuplicateCondition;
                    if (contradiction)
                        yield return ProblematicCommandTextReason.ContradictoryCondition;

                    static bool Conflicts(string first, string second) => first switch
                    {
                        "=" => second is "<>" or "<" or ">",
                        "<>" => second == "=",
                        "<" => second is "=" or ">" or ">=",
                        ">" => second is "=" or "<" or "<=",
                        "<=" => second == ">",
                        ">=" => second == "<",
                        "IS NULL" => second == "IS NOT NULL",
                        "IS NOT NULL" => second == "IS NULL",
                        _ => false,
                    };

                    // 照合順序によっては、末尾の空白 (SQL Server など)、かなや全角と半角 (Japanese_CI_AS など)、アクセントの違いを無視して等しくなる。
                    // 確実に違うと言えるよう、 ASCII だけの文字列を、末尾の空白を除き、大文字と小文字を区別せずに比べる。
                    // リテラルは引用符を含むため、閉じる引用符を除いてから末尾の空白を除く。
                    static bool AreDifferentStrings(string first, string second)
                    {
                        static bool IsAscii(string text) => text.All(c => c <= '\x7F');

                        return IsAscii(first) && IsAscii(second)
                            && !string.Equals(first.Substring(0, first.Length - 1).TrimEnd(' '), second.Substring(0, second.Length - 1).TrimEnd(' '), StringComparison.OrdinalIgnoreCase);
                    }
                }

                var outer = new Stack<ConditionComparisonLevel>();
                var level = new ConditionComparisonLevel(isInCondition: false);
                for (int i = 0; i < tokens.Count; i++)
                {
                    // 後から AND と OR が混在することがあるため、段が終わってから判定する。
                    switch (tokens[i].Kind)
                    {
                        case SqlTokenKind.OpenParenthesis:
                            outer.Push(level);
                            level = new(level.IsInCondition);
                            if (!IsOpenRoundParenthesis(i) || !level.IsInCondition)
                                continue;
                            break;
                        case SqlTokenKind.Word when IsWord(i, "CASE"):
                            outer.Push(level);
                            level = new(isInCondition: false, isSimpleCase: !IsWord(i + 1, "WHEN"));
                            continue;
                        case SqlTokenKind.CloseParenthesis:
                        case SqlTokenKind.Word when IsWord(i, "END"):
                            foreach (var reason in EvaluateLevel(level))
                                yield return reason;
                            level = outer.Count > 0 ? outer.Pop() : new(isInCondition: false);
                            continue;
                        case SqlTokenKind.Semicolon:
                            foreach (var reason in EvaluateLevel(level))
                                yield return reason;
                            foreach (var parent in outer)
                            {
                                foreach (var reason in EvaluateLevel(parent))
                                    yield return reason;
                            }
                            outer.Clear();
                            level = new(isInCondition: false);
                            continue;
                        case SqlTokenKind.Word:
                            bool startsClause = IsConditionClauseWord(i);
                            if (startsClause || IsOtherClauseWord(i))
                            {
                                foreach (var reason in EvaluateLevel(level))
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
                            else if (IsWord(i, "AND"))
                            {
                                if (level.IsInBetween)
                                {
                                    level.IsInBetween = false;
                                    continue;
                                }
                                level.HasAnd = true;
                            }
                            else if (IsWord(i, "OR"))
                                level.HasOr = true;
                            else
                                continue;
                            break;
                        default:
                            continue;
                    }

                    // break した字句 (条件を書く句の始まり、 AND / OR、条件の中の丸括弧) の直後を、条件の始まりとして読む。
                    if (TryReadSimpleCondition(i + 1, out var condition))
                        (level.Conditions ??= []).Add(condition);
                }

                outer.Push(level);
                foreach (var remaining in outer)
                {
                    foreach (var reason in EvaluateLevel(remaining))
                        yield return reason;
                }
            }

            foreach (var reason in FindDuplicateOrContradictoryConditions())
                yield return reason;
        }

        // 常に真になる条件や同じもの同士の比較の検出で、括弧や CASE の段ごとに持つ状態。
        private sealed class ConditionLevel(bool isInCondition, bool isSimpleCase = false)
        {
            public bool IsInCondition { get; } = isInCondition;

            // 単純 CASE (CASE expr WHEN ...) の中か。単純 CASE の WHEN は値であり条件ではない。
            public bool IsSimpleCase { get; } = isSimpleCase;

            // BETWEEN の後で、対になる AND をまだ読んでいないか。
            public bool IsInBetween { get; set; }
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

        // 比較しやすいようにオペランドの順序と演算子をそろえた単純な条件。
        private readonly struct NormalizedCondition(string left, string op, string? right = null, object? literal = null)
        {
            public string Left { get; } = left;

            public string Operator { get; } = op;

            public string? Right { get; } = right;

            public object? Literal { get; } = literal;
        }

        // 条件の重複と矛盾の検出で、括弧や CASE の段ごとに持つ状態。
        private sealed class ConditionComparisonLevel(bool isInCondition, bool isSimpleCase = false)
        {
            public bool IsInCondition { get; } = isInCondition;

            // 単純 CASE (CASE expr WHEN ...) の中か。単純 CASE の WHEN は値であり条件ではない。
            public bool IsSimpleCase { get; } = isSimpleCase;

            // BETWEEN の後で、対になる AND をまだ読んでいないか。
            public bool IsInBetween { get; set; }

            public bool HasAnd { get; set; }

            public bool HasOr { get; set; }

            public List<NormalizedCondition>? Conditions { get; set; }
        }

        // AND と OR の混在の検出で、括弧や CASE の段ごとに持つ状態。
        private sealed class LogicalOperatorLevel(bool isInCondition)
        {
            public bool IsInCondition { get; } = isInCondition;

            public bool HasAnd { get; set; }

            public bool HasOr { get; set; }

            // BETWEEN の後で、対になる AND をまだ読んでいないか。
            public bool IsInBetween { get; set; }
        }

        // UPDATE の SET 句の検証 (AND と同じ列への重複代入) で、括弧や CASE の段ごとに持つ状態。
        private sealed class SetClauseLevel(bool isInUpdate = false, bool isInSet = false, int columnIndex = -1)
        {
            private HashSet<string>? _assignedColumns;

            public bool IsInUpdate { get; } = isInUpdate;

            public bool IsInSet { get; } = isInSet;

            // BETWEEN の後で、対になる AND をまだ読んでいないか。
            public bool IsInBetween { get; set; }

            // SET 句の中で、代入先の列名が来るトークンの位置 (SET や括弧の外のカンマの直後)。該当しない場合は -1。
            public int ColumnIndex { get; set; } = columnIndex;

            public bool TryAddAssignedColumn(string column)
                => (_assignedColumns ??= new HashSet<string>(StringComparer.Ordinal)).Add(column);
        }

        // ORDER BY / GROUP BY 句の検出で、括弧や CASE の段ごとに持つ状態。
        private sealed class OrderOrGroupByLevel(bool isInClause = false, int itemIndex = -1)
        {
            public bool IsInClause { get; } = isInClause;

            // ORDER BY / GROUP BY 句の項目が始まるトークンの位置。該当しない場合は -1。
            public int ItemIndex { get; set; } = itemIndex;
        }
    }
}
