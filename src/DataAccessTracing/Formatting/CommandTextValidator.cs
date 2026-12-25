#if COMMAND_TEXT_VALIDATION
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Formatting
{
    // コマンドテキストの書き方の誤りを、字句 (SqlTokenizer) だけを見て検出する。構文解析はしない。
    // パラメーターの値によって結果が変わる条件 (@flag = 1 など) を検出しないよう、展開前のコマンドテキストを渡す。
    internal sealed partial class CommandTextValidator
    {
        // 条件を書く句の始まりの語。
        private static readonly string[] s_conditionClauseWords = ["WHERE", "HAVING", "ON", "WHEN"];

        // 条件を書く句を終わらせる語。代入 (SET A = NULL や EXEC P @a = NULL など) や値の指定を、条件と誤認しないようにする。
        // ON DUPLICATE KEY UPDATE や ON CONFLICT ... DO UPDATE SET の ON も、続く UPDATE や DO で条件の外になる。
        private static readonly string[] s_otherClauseWords =
            ["SELECT", "FROM", "SET", "VALUES", "GROUP", "QUALIFY", "ORDER", "UNION", "INTERSECT", "EXCEPT", "MINUS", "LIMIT", "OFFSET", "FETCH", "FOR", "WINDOW",
             "RETURNING", "OPTION", "THEN", "ELSE", "UPDATE", "INSERT", "DELETE", "MERGE", "INTO", "USING", "JOIN", "APPLY", "DO", "EXEC", "EXECUTE", "CALL", "DECLARE"];

        private static readonly string[]?[] s_otherClauseWordsByFirstChar = GroupByFirstChar(s_otherClauseWords);

        // s_otherClauseWords のうち、副問い合わせか文の始まりの語。 ( や SET IDENTITY_INSERT T ON の直後など、値を書く位置と同じ位置にも書く。
        private static readonly string[] s_queryOrStatementWords =
            ["SELECT", "VALUES", "SET", "UPDATE", "INSERT", "DELETE", "MERGE", "DO", "EXEC", "EXECUTE", "CALL", "DECLARE"];

        // 値と値の間に書く演算子の語。列名にもできるデータベースがある語 (LIKE など) を含むため、 IsInfixOperator で判定する。
        private static readonly string[] s_infixOperatorWords =
            ["AND", "OR", "XOR", "IS", "IN", "LIKE", "ILIKE", "GLOB", "REGEXP", "RLIKE", "MATCH", "ESCAPE", "BETWEEN", "DIV", "MOD"];

        // 条件を書く句と演算子のほかに、直後に値を書く語 (CASE の中の WHEN は s_conditionClauseWords に含む)。
        private static readonly string[] s_operandLeadingWords = ["CASE", "THEN", "ELSE", "SELECT"];

        // 値を書く位置 (IsOperandStart) のほかに、直後にパラメーターを書く語。 INTERVAL と BINARY は、 MySQL の INTERVAL ?days DAY と BINARY ?name。
        private static readonly string[] s_parameterLeadingWords = ["LIMIT", "OFFSET", "INTERVAL", "BINARY"];

        // 結合の種類を表す語。 ON 句の直後に次の結合が続く場合 (ON T.A = T.A LEFT JOIN ...) の条件の終わりとする。
        private static readonly string[] s_joinModifierWords = ["INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS", "NATURAL", "STRAIGHT_JOIN"];

        // SQL Server の結合ヒント (LEFT HASH JOIN など)。
        private static readonly string[] s_joinHintWords = ["LOOP", "HASH", "MERGE", "REMOTE"];

        // いずれかの検出に必要な語。どれも含まないコマンド (INSERT や単純な SELECT など) は、字句に分けずに済ませる。
        // NULL と AND は、条件を書く句か UPDATE の中でしか検出につながらないため含めない。 IN は、 HasRequiredWord で別に探す。
        private static readonly string[] s_requiredWords = ["WHERE", "HAVING", "ON", "WHEN", "UPDATE", "DELETE", "ORDER", "GROUP", "LIMIT", "OFFSET"];

        private readonly string _commandText;

        // 空白とコメントを除いた字句。
        private readonly List<SqlToken> _tokens;

        private readonly ParameterBindingMode _bindingMode;

        private CommandTextValidator(string commandText, List<SqlToken> tokens, ParameterBindingMode bindingMode)
        {
            _commandText = commandText;
            _tokens = tokens;
            _bindingMode = bindingMode;
        }

        // コマンドテキストの書き方の誤りの理由を、次の一覧の順に返す (同じ理由を複数回返すこともある)。
        // ただし、条件の問題 (AlwaysTrueCondition から MixedAndOrWithoutParentheses まで) は 1 回の走査で見つけた順に返す。 DuplicateCondition、 ContradictoryCondition、 NotEqualJoinedByOr は、括弧などの段が終わったときにこの順で返す。
        // SET 句の問題と ORDER BY / GROUP BY 句の問題も、それぞれ 1 回の走査で見つけた順に返す。
        // 呼び出し側が、 ValidationSuppressedCommandTextHashes などで抑止された理由を飛ばして次の理由を通知できるよう、最初の 1 つだけでなくすべて返す。
        // 結果は CommandTextAnalysis がキャッシュする。
        // 検査を追加するときは、 CommandTextIssue の並びも合わせる。
        // - AlwaysTrueCondition: 条件を書く句 (WHERE / HAVING / ON / WHEN) の中の、 TRUE と常に真になる数値同士・文字列同士・真偽値同士のリテラルの比較 (1 = 1、 2 > 1、 'a' = 'a'、 TRUE = TRUE など) と、句の最初の 0 以外の数値 (WHERE 1 など)
        // - LiteralUsedAsCondition: 条件を書く句の中の、 AND / OR の後の単独の数値か文字列 (A = 1 OR 2、 N = 'a' OR 'b' など)
        // - SelfComparison: 条件を書く句の中の、同じ列やパラメーター同士の比較 (A = A、 T.A >= T.A、 @p = @p など)
        // - DuplicateCondition: 同じ段での条件の重複 (A = 1 OR A = 1 など)
        // - ContradictoryCondition: 同じ段で AND で結んだ条件の矛盾 (A = 1 AND A = 2、 A > 10 AND A < 5、 A = 1 AND A IS NULL など)
        // - NotEqualJoinedByOr: 同じ段で OR で結んだ、同じ列やパラメーターと違う値との <> (A <> 1 OR A <> 2 など)
        // - MixedAndOrWithoutParentheses: 条件を書く句の中の、括弧なしで AND と OR を混ぜた条件 (A = 1 AND B = 2 OR C = 3 など)
        // - ChainedComparison: 条件を書く句の中の、続けて書いた比較 (1 < A < 10 など)
        // - MissingCommaInList: IN / NOT IN のリストに、カンマなしで並んだ文字列リテラル (IN ('a' 'b', 'c') など)
        // - NullComparison: 条件を書く句の中の、比較演算子による NULL との比較 (A = NULL、 A <> NULL など)、 CASE の WHEN NULL、 IN / NOT IN のリスト内の NULL
        // - JoinConditionWithoutJoinedTable: 結合先のテーブルを一度も参照せず、ほかのテーブルの列同士を比べている結合の ON (JOIN V ON T.Id = U.TId など)
        // - UnreachableWhenClause: 前の WHEN 句が必ず先に当てはまるため選ばれない、 CASE の WHEN 句 (WHEN A = 1 ... WHEN A = 1、 WHEN A >= 60 ... WHEN A >= 80 など)
        // - MissingWhereClause: WHERE のない UPDATE / DELETE (UPDATE T SET A = 1、 DELETE FROM T など)
        // - AndInSetClause: UPDATE 文の SET 句の中の、括弧の外の AND (UPDATE T SET A = 1 AND B = 2 など)
        // - DuplicateColumnInSetClause: UPDATE 文の SET 句の中の、同じ列への複数回の代入 (UPDATE T SET A = 1, A = 2 など)
        // - SelfAssignmentInSetClause: UPDATE 文の SET 句の中の、自分自身への代入 (UPDATE T SET Name = Name など)。 ON DUPLICATE KEY UPDATE と ON CONFLICT ... DO UPDATE は対象外
        // - StringLiteralInOrderOrGroupByClause: ORDER BY / GROUP BY 句の単独の文字列リテラル (ORDER BY 'CreatedAt' DESC など)
        // - ParameterInOrderOrGroupByClause: ORDER BY / GROUP BY 句の単独のパラメーター (ORDER BY @sort DESC など)。ウィンドウの定義 (OVER (ORDER BY @x) など) は対象外
        // - OffsetWithoutOrderByClause: ORDER BY のない OFFSET (LIMIT 10 OFFSET 20、 LIMIT 20, 10 など)。 OFFSET 0 と、 1 行だけを読む場合は対象外
        // AlwaysTrueCondition と SelfComparison の判定では、式 (1 + 1 = 2 など) や NOT の直後の条件、単純 CASE の WHEN 句は対象外。
        // 結合の ON 句の条件全体が常に真の場合 (JOIN ... ON TRUE、 JOIN ... ON 1 = 1) は、 AlwaysTrueCondition の対象外 (MERGE の ON は対象)。
        internal static IEnumerable<CommandTextIssue> Validate(string commandText, ParameterBindingMode bindingMode)
        {
            if (!HasRequiredWord(commandText) || !TryTokenize(commandText, out List<SqlToken> tokens))
                yield break;

            static bool HasRequiredWord(string text)
            {
                foreach (var word in s_requiredWords)
                {
                    if (text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
                return HasInWord(text);

                // INSERT、 INTO、 JOIN などの一部にもなるため、単独の語だけを探す。
                static bool HasInWord(string text)
                {
                    for (int start = text.IndexOf("IN", StringComparison.OrdinalIgnoreCase); start >= 0; start = text.IndexOf("IN", start + 2, StringComparison.OrdinalIgnoreCase))
                    {
                        int end = start + 2;
                        if ((start == 0 || !SqlTokenizer.IsIdentifierCharacter(text[start - 1]))
                            && (end == text.Length || !SqlTokenizer.IsIdentifierCharacter(text[end])))
                            return true;
                    }
                    return false;
                }
            }

            // 空白とコメントは条件の判定に関係しないため除く。 <> や小数のように複数の字句からなるものは、位置が隣接しているかで判定する。
            tokens.RemoveAll(static token => token.Kind is SqlTokenKind.Whitespace or SqlTokenKind.Comment);

            var validator = new CommandTextValidator(commandText, tokens, bindingMode);
            foreach (var reason in validator.FindConditionProblems())
                yield return reason;
            if (validator.HasChainedComparison())
                yield return CommandTextIssue.ChainedComparison;
            if (validator.HasMissingCommaInList())
                yield return CommandTextIssue.MissingCommaInList;
            if (validator.HasNullComparison())
                yield return CommandTextIssue.NullComparison;
            if (validator.HasJoinConditionWithoutJoinedTable())
                yield return CommandTextIssue.JoinConditionWithoutJoinedTable;
            if (validator.HasUnreachableWhenClause())
                yield return CommandTextIssue.UnreachableWhenClause;
            if (validator.HasUpdateOrDeleteWithoutWhere())
                yield return CommandTextIssue.MissingWhereClause;
            foreach (var reason in validator.FindSetClauseProblems())
                yield return reason;
            foreach (var reason in validator.FindOrderOrGroupByProblems())
                yield return reason;
            if (validator.HasOffsetWithoutOrderBy())
                yield return CommandTextIssue.OffsetWithoutOrderByClause;
        }

        // コマンドテキストを、空白とコメントを含む字句に分ける。
        // 方言によって字句の区切りが変わる場合は、文字列やコメントの中を条件などと誤認しないよう、検証の対象外として false を返す。
        // 入れ子のコメント (/* /* */ */) は、 PostgreSQL や SQL Server では入れ子になるが、 MySQL や Oracle では最初の */ で終わる。
        // 単独の # は MySQL では行末までのコメントになる (PostgreSQL では演算子)。 #T (SQL Server の一時テーブル) は 1 つの語になるため該当しない。
        private static bool TryTokenize(string commandText, out List<SqlToken> tokens)
        {
            tokens = SqlTokenizer.Tokenize(commandText);
            for (int i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (SqlTokenizer.IsAmbiguousLiteral(commandText, tokens, i))
                    return false;
                if (token.Kind == SqlTokenKind.Comment && commandText[token.Start] == '/'
                    && commandText.IndexOf("/*", token.Start + 2, token.Length - 2, StringComparison.Ordinal) >= 0)
                    return false;
                if (token.Kind == SqlTokenKind.Word && token.Length == 1 && commandText[token.Start] == '#')
                    return false;
            }
            return true;
        }

        private bool Is(int index, SqlTokenKind kind) => index >= 0 && index < _tokens.Count && _tokens[index].Kind == kind;

        private bool IsWord(int index, string word)
            => Is(index, SqlTokenKind.Word) && MatchesWord(index, _tokens[index], word);

        // 字句ごとに何度も呼ぶため、呼び出しのたびにクロージャーとデリゲートを作る Array.Exists とラムダは使わず、ループで判定する。
        // 候補の語ごとに同じ処理を繰り返さないよう、字句の種類の確認と取得はループの前に済ませる。
        private bool IsAnyWord(int index, string[] words)
        {
            if (!Is(index, SqlTokenKind.Word))
                return false;

            SqlToken token = _tokens[index];
            foreach (var word in words)
            {
                if (MatchesWord(index, token, word))
                    return true;
            }
            return false;
        }

        // 先頭文字 (ASCII 英字) ごとに語をまとめ、候補が多いキーワード一覧の線形探索を絞る。
        private static string[]?[] GroupByFirstChar(string[] words)
        {
            var groups = new List<string>?[26];
            foreach (var word in words)
            {
                int bucket = (word[0] | 0x20) - 'a';
                (groups[bucket] ??= []).Add(word);
            }
            var result = new string[]?[26];
            for (int i = 0; i < groups.Length; i++)
            {
                if (groups[i] is { } group)
                    result[i] = group.ToArray();
            }
            return result;
        }

        private bool IsAnyWord(int index, string[]?[] wordsByFirstChar)
        {
            if (!Is(index, SqlTokenKind.Word))
                return false;

            int bucket = (_commandText[_tokens[index].Start] | 0x20) - 'a';
            return (uint)bucket < 26 && wordsByFirstChar[bucket] is { } candidates && IsAnyWord(index, candidates);
        }

        // 修飾した名前 (T.End、 T.Offset など) の . の後の部分と、名前付きパラメーター (:end、 ?end など) の名前は、キーワードとみなさない。
        // 小数点で終わる数値 (0.) の直後の語は、修飾した名前ではない。
        private bool MatchesWord(int index, SqlToken token, string word)
            => MatchesText(token, word)
                && !(IsSymbol(index - 1, '.') && !IsDigits(index - 2))
                && !IsParameterName(index);

        // : か ? に空白なしで続く、パラメーターの名前 (:name と、 MySQL の ?name) か。
        // 位置指定では、 ? だけで 1 つのパラメーターになるため、続く語 (LIMIT ?OFFSET ? の OFFSET など) は名前ではない。
        private bool IsParameterName(int index)
            => Is(index, SqlTokenKind.Word) && (IsSymbol(index - 1, ':') || (_bindingMode != ParameterBindingMode.Positional && IsQuestionMarkParameter(index - 1)))
                && FollowsWithoutSpace(index);

        // パラメーターの ? (? だけのものと、 MySQL の ?name の ?) か。
        // 値を書く位置にも LIMIT などの直後にもない ? は、 PostgreSQL の jsonb の演算子で、続く語 (T.Data ?CASE ... の CASE など) は名前ではない。
        private bool IsQuestionMarkParameter(int index)
        {
            if (!IsSymbol(index, '?'))
                return false;
            if (!QuestionMarkParameters.TryGetValue(index, out bool isParameter))
            {
                isParameter = IsOperandStart(index) || IsAnyWord(index - 1, s_parameterLeadingWords);
                QuestionMarkParameters.Add(index, isParameter);
            }
            return isParameter;
        }

        // ? の位置ごとの、 IsQuestionMarkParameter の結果。
        // 判定は前の ? にさかのぼることがあり、覚えておかないと、 ? と演算子の語が続くとき (?AND ?AND ... など) に判定の回数が指数的に増える。
        private Dictionary<int, bool> QuestionMarkParameters => field ??= [];

        private bool MatchesText(SqlToken token, string text)
            => token.Length == text.Length
                && string.Compare(_commandText, token.Start, text, 0, text.Length, StringComparison.OrdinalIgnoreCase) == 0;

        // Other は 1 文字ずつの字句になる。
        private bool IsSymbol(int index, char symbol) => Is(index, SqlTokenKind.Other) && _commandText[_tokens[index].Start] == symbol;

        private bool FollowsWithoutSpace(int index) => index < _tokens.Count && _tokens[index - 1].Start + _tokens[index - 1].Length == _tokens[index].Start;

        private bool IsDigits(int index)
        {
            if (!Is(index, SqlTokenKind.Word))
                return false;
            for (int position = _tokens[index].Start; position < _tokens[index].Start + _tokens[index].Length; position++)
            {
                if (_commandText[position] is not (>= '0' and <= '9'))
                    return false;
            }
            return true;
        }

        // 文字列リテラル ('...' と N'...') を読む。 literal は、 N を除いた '...' の字句。
        // N は文字の型を表すだけで、中身の読み方を変えない。
        // E'...' (エスケープの解釈が変わる) や X'...' と B'...' (バイナリ) は、テキストだけでは値を比べられないため対象外とする。
        private bool TryReadStringLiteral(ref int index, out SqlToken literal)
        {
            literal = default;
            int position = IsWord(index, "N") && FollowsWithoutSpace(index + 1) ? index + 1 : index;
            if (!Is(position, SqlTokenKind.Quoted) || _commandText[_tokens[position].Start] != '\'')
                return false;
            literal = _tokens[position];
            index = position + 1;
            return true;
        }

        // パラメーター (@p、 $1、 ?、 :p、 ?p) を読む。
        private bool TryReadParameter(ref int index)
        {
            // @p か $1 の形のパラメーターか。 SQL Server のシステム関数 (@@SPID など) と疑似列 ($IDENTITY など) は含めない。
            bool IsPrefixedParameter(int index)
            {
                if (!Is(index, SqlTokenKind.Word) || _tokens[index].Length < 2)
                    return false;
                int start = _tokens[index].Start;
                char second = _commandText[start + 1];
                return _commandText[start] switch
                {
                    '@' => second != '@',
                    '$' => second is >= '0' and <= '9',
                    _ => false,
                };
            }

            if (IsParameterName(index + 1))
            {
                index += 2;
                return true;
            }
            if (IsPrefixedParameter(index) || IsSymbol(index, '?'))
            {
                index++;
                return true;
            }
            return false;
        }

        private static bool IsAscii(string text)
        {
            foreach (char c in text)
            {
                if (c > '\x7F')
                    return false;
            }
            return true;
        }

        // T.A のような修飾名を区切る . か。
        private bool IsQualifierSeparator(int index) => IsSymbol(index, '.') && FollowsWithoutSpace(index);

        // 列 (T.A のように . で区切ったものを含む) やパラメーターを、コマンドテキスト上の文字列として読む。
        // 同じものかどうかは文字列が一致するかで判定するため、大文字と小文字の違いや別名による違い (A と a、 T.A と A など) は同じとみなさない。
        private bool TryReadReference(ref int index, out string reference)
        {
            // 識別子 (A、 "A"、 [A] など。数値のリテラルを除く) か。 @p や $1 のパラメーターも語として含む。
            // 位置指定の ? は、同じ字面でも別々の値が割り当てられるため含まない (Other の字句のため識別子にならない)。
            // NULL は識別子ではないため含まない (NULL = NULL は NullComparison とする)。
            // TRUE / FALSE も真偽値のリテラルのため含まない (TRUE = TRUE は NULL にならず常に真のため、 SelfComparison ではなく AlwaysTrueCondition とする)。
            // ただし、 . で区切った名前の一部 (T.FALSE、 TRUE.A など) は列名などと分かるため含める。
            // 修飾しない TRUE / FALSE は列名にもできる (SQL Server の SET TRUE = 1 など) が、リテラルと区別できないためリテラルとする。
            bool IsIdentifier(int index, bool isQualified)
                => (Is(index, SqlTokenKind.Word) && !IsDigits(index) && !IsWord(index, "NULL")
                        && (isQualified || !(IsWord(index, "TRUE") || IsWord(index, "FALSE"))))
                    || (Is(index, SqlTokenKind.Quoted) && _commandText[_tokens[index].Start] is not ('\'' or '$'));

            reference = "";
            int first = index;
            if (IsParameterName(index + 1))
            {
                // OraclePositional では、同じ名前のプレースホルダーにも出てくる順に別の値が割り当てられるため対象外とする。
                if (_bindingMode == ParameterBindingMode.OraclePositional)
                    return false;
                index += 2;
            }
            else
            {
                if (!IsIdentifier(index, IsQualifierSeparator(index + 1)))
                    return false;
                index++;
                while (IsQualifierSeparator(index) && IsIdentifier(index + 1, isQualified: true) && FollowsWithoutSpace(index + 1))
                    index += 2;
            }
            var last = _tokens[index - 1];
            reference = _commandText.Substring(_tokens[first].Start, last.Start + last.Length - _tokens[first].Start);
            return true;
        }

        // 識別子の外側の囲み ("A"、 [A]、 `A`) を外した名前。
        private string GetUnquotedName(int index)
        {
            SqlToken token = _tokens[index];
            string text = _commandText.Substring(token.Start, token.Length);
            if (token.Kind != SqlTokenKind.Quoted)
                return text;

            // 閉じていない囲みは、外さずにそのまま返す。
            char close = text[0] == '[' ? ']' : text[0];
            if (text.Length < 2 || text[text.Length - 1] != close)
                return text;
            // 囲みの中で二重にした記号 ("a""b"、 [a]]b]) は、 1 文字を表す。
            return text.Substring(1, text.Length - 2).Replace(new string(close, 2), close.ToString());
        }

        // 1 文字 (second が null) か 2 文字の記号を、比較演算子の文字列にする。比較演算子でなければ null を返す。
        // 字句ごとに文字列を作らないよう、文字で判定して定数を返す。
        // SQLite の == は = と同じ意味のため、 = にそろえる (ほかのデータベースではエラーになる)。
        private static string? ToComparisonOperator(char first, char? second = null) => first switch
        {
            '=' when second is null or '=' => "=",
            '!' when second == '=' => "!=",
            '<' => second switch
            {
                null => "<",
                '=' => "<=",
                '>' => "<>",
                _ => null,
            },
            '>' => second switch
            {
                null => ">",
                '=' => ">=",
                _ => null,
            },
            _ => null,
        };

        // 比較演算子を読む。
        private bool TryReadOperator(ref int index, out string op)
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

        // 丸括弧か。 ARRAY[...] の角かっこも括弧の字句になるため、文字で区別する。
        private bool IsOpenRoundParenthesis(int index) => Is(index, SqlTokenKind.OpenParenthesis) && _commandText[_tokens[index].Start] == '(';

        private bool IsCloseRoundParenthesis(int index) => Is(index, SqlTokenKind.CloseParenthesis) && _commandText[_tokens[index].Start] == ')';

        // 開き丸括弧を飛ばして index を進め、飛ばした数を返す。
        private int SkipOpenRoundParentheses(ref int index)
        {
            int count = 0;
            for (; IsOpenRoundParenthesis(index); index++)
                count++;
            return count;
        }

        // 閉じ丸括弧を count 個飛ばして index を進める。途中に閉じ丸括弧以外があれば false を返す。
        private bool TrySkipCloseRoundParentheses(ref int index, int count)
        {
            for (; count > 0; count--, index++)
            {
                if (!IsCloseRoundParenthesis(index))
                    return false;
            }
            return true;
        }

        // 開き括弧から対応する閉じ括弧まで (index が括弧でなければ 1 つの字句) を飛ばす。
        private void SkipParentheses(ref int index)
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

        private bool IsConditionClauseWord(int index)
        {
            // SQL Server の SET NOCOUNT ON や SET NOCOUNT, XACT_ABORT ON の ON。後には条件ではなく、次の文が続く。
            // JOIN か MERGE の USING の直後の Set は、テーブル名 (PostgreSQL の JOIN Set s ON ... など)。
            bool IsOnOfSetOption(int index)
            {
                int setIndex = index - 2;
                while (Is(setIndex, SqlTokenKind.Comma))
                    setIndex -= 2;
                return IsWord(index, "ON") && IsWord(setIndex, "SET") && !IsWord(setIndex - 1, "JOIN") && !IsWord(setIndex - 1, "USING");
            }

            return IsAnyWord(index, s_conditionClauseWords) && !IsOnOfSetOption(index);
        }

        // 条件を書く句を終わらせる、ほかの句か文の始まりか。
        // 値を書く位置にある語 (A = Offset の Offset など) は、句の始まりではなく列名。 IS [NOT] DISTINCT FROM の FROM も、同じ判定で除かれる。
        // QUALIFY、 IF、 START WITH などの後にも条件を書くが、条件の終わりとしてだけ扱い、後の条件は検査しない (CONNECT BY 1 = 1 のような慣用句もあるため)。
        private bool IsOtherClauseWord(int index)
        {
            // Oracle の階層問い合わせの句。 Start や Connect という名前の列と区別するため、 2 語で判定する。
            bool IsHierarchicalClause(int index)
                => (IsWord(index, "START") && IsWord(index + 1, "WITH")) || (IsWord(index, "CONNECT") && IsWord(index + 1, "BY"));

            return (IsAnyWord(index, s_otherClauseWordsByFirstChar) && (!IsOperandStart(index) || IsAnyWord(index, s_queryOrStatementWords)))
                || IsHierarchicalClause(index)
                || IsControlFlowStatement(index);
        }

        // SQL Server の IF 文か WHILE 文の始まりか。前の文に、セミコロンなしで続けて書ける。
        // 値を書く位置の語は、列名か関数 (MySQL の IF(...))。
        private bool IsControlFlowStatement(int index)
        {
            // BINARY IF(...) と INTERVAL IF(...) DAY の IF。 IsOperandStart では、値を書く位置とみなされない。
            bool IsFunctionAfterOperator(int index)
                => IsOpenRoundParenthesis(index + 1) && (IsWord(index - 1, "BINARY") || IsWord(index - 1, "INTERVAL"));

            return (IsWord(index, "WHILE") || (IsWord(index, "IF") && !IsFunctionAfterOperator(index))) && !IsOperandStart(index);
        }

        // 句の始まり、演算子、 CASE の中の語などの直後で、値を書く位置か。
        // この位置にある OFFSET、 LEFT、 END などの語は、句の始まりや CASE の終わりではなく、列 (T.A = Offset) か関数 (T.A = LEFT(T.B, 3))。
        private bool IsOperandStart(int index)
        {
            int previous = index - 1;
            // . は、 0. のような数値の小数点でなければ、修飾名の区切り。 } は、 ODBC の {d '2020-01-01'} などの終わり。
            if (Is(previous, SqlTokenKind.Other))
                return !IsQuestionMarkParameter(previous)
                    && !(IsSymbol(previous, '.') && IsDigits(previous - 1))
                    && !IsSymbol(previous, '}');
            // 値の後の NOT (A NOT LIKE B) は、演算子の一部で、直後には値ではなく LIKE などを書く。
            if (IsWord(previous, "NOT"))
                return IsOperandStart(previous);
            // ORDER BY や PARTITION BY などの BY。値を書く位置にある By (OR By THEN など) は、列名。
            if (IsWord(previous, "BY"))
                return !IsOperandStart(previous);
            // DISTINCT と FROM は、 IS DISTINCT FROM B のほか、関数の引数 (COUNT(DISTINCT B)、 TRIM('x' FROM B) など) にもある。
            return Is(previous, SqlTokenKind.OpenParenthesis) || Is(previous, SqlTokenKind.Comma)
                || IsConditionClauseWord(previous) || IsAnyWord(previous, s_operandLeadingWords)
                || IsWord(previous, "DISTINCT") || IsWord(previous, "FROM") || IsInfixOperator(previous);
        }

        // 値を書く位置にある語 (ELSE Like END の Like など) は、演算子ではなく列名。
        private bool IsInfixOperator(int index) => IsAnyWord(index, s_infixOperatorWords) && !IsOperandStart(index);

        // CASE か BEGIN を閉じる END か。 End という名前の列 (T.End = 1、 MAX(End) など) と区別する。
        private bool IsEndKeyword(int index) => IsWord(index, "END") && EndKeywordIndexes.Contains(index);

        // END を含むコマンドテキストだけで必要なため、最初に使うときに作る。
        private HashSet<int> EndKeywordIndexes => field ??= FindEndKeywords();

        private HashSet<int> FindEndKeywords()
        {
            var indexes = new HashSet<int>();
            // まだ閉じていない段が、 CASE (true) か括弧 (false) か。
            var isCaseLevels = new Stack<bool>();
            for (int i = 0; i < _tokens.Count; i++)
            {
                switch (_tokens[i].Kind)
                {
                    case SqlTokenKind.OpenParenthesis:
                        isCaseLevels.Push(false);
                        break;
                    case SqlTokenKind.CloseParenthesis when isCaseLevels.Count > 0:
                        isCaseLevels.Pop();
                        break;
                    case SqlTokenKind.Semicolon:
                        isCaseLevels.Clear();
                        break;
                    case SqlTokenKind.Word when IsWord(i, "CASE"):
                        isCaseLevels.Push(true);
                        break;
                    case SqlTokenKind.Word when IsWord(i, "END") && !IsOperandStart(i):
                        // 括弧の直下の End は、列か別名 (MAX(End)、 (SELECT MAX(B) End FROM U) など)。
                        // 括弧の外の別名 (SELECT MAX(B) End FROM U) は BEGIN を閉じる END と区別できないが、条件の外のため検出に影響しない。
                        if (isCaseLevels.Count == 0)
                        {
                            indexes.Add(i);
                        }
                        else if (isCaseLevels.Peek())
                        {
                            isCaseLevels.Pop();
                            indexes.Add(i);
                        }
                        break;
                }
            }
            return indexes;
        }

        // IS [NOT] DISTINCT FROM の FROM は、句の始まりではなく比較演算子の一部。
        private bool IsFromOfDistinctFrom(int index) => IsWord(index, "FROM") && IsWord(index - 1, "DISTINCT");

        // SQL Server の結合ヒント (LEFT MERGE JOIN など) の MERGE は、 MERGE 文の始まりではない。
        private bool IsMergeJoinHint(int index) => IsWord(index, "MERGE") && IsWord(index + 1, "JOIN");

        // ON を持たない結合 (CROSS JOIN、 NATURAL JOIN) か。結合の種類 (NATURAL LEFT JOIN など) と結合ヒントは飛ばす。
        private bool IsJoinWithoutOn(int joinIndex)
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

        // SQL Server の UPDATE STATISTICS は、統計情報の更新で行の更新ではない。
        // UPDATE STATISTICS の直後にはテーブル名が来るため、直後が SET なら Statistics という名前のテーブルの更新とする。
        private bool IsUpdateStatistics(int index)
            => IsWord(index + 1, "STATISTICS") && !IsWord(index + 2, "SET");

        // SQL Server の SET NOCOUNT ON の ON か。後には、セミコロンなしで次の文が続くことが多い。
        // 直後の UPDATE / DELETE は、 ON DELETE CASCADE などではなく次の文の始まりとする。
        private bool IsOnOfSetNocountOn(int index)
            => IsWord(index, "ON") && IsWord(index - 1, "NOCOUNT") && IsWord(index - 2, "SET");
    }
}
#endif
