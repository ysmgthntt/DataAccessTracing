#if COMMAND_TEXT_VALIDATION
namespace DataAccessTracing.Formatting
{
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
