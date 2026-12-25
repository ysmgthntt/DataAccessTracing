#if COMMAND_TEXT_VALIDATION
using System.Text;

namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // 前の WHEN 句が必ず先に当てはまるため、決して選ばれない CASE の WHEN 句があるか。
        // 同じ条件を繰り返した場合と、範囲の順番を間違えた場合 (WHEN S >= 60 の後の WHEN S >= 80) がある。
        private bool HasUnreachableWhenClause()
        {
            // 行の値を参照する字句 (列名と COUNT(*) の *) か。
            // 列名は、値を書く位置にある語のうち、直後に値を書く語 (CASE や SELECT など)、関数名、パラメーター、リテラルを除いたもの。
            // CAST(1 AS INTEGER) の AS や INTEGER は、値を書く位置にないため含めない。
            bool RefersToRow(int index)
            {
                if (IsSymbol(index, '*'))
                    return IsOpenRoundParenthesis(index - 1);
                if (!IsOperandStart(index) || IsOperandStart(index + 1) || IsOpenRoundParenthesis(index + 1))
                    return false;
                char first = _commandText[_tokens[index].Start];
                if (Is(index, SqlTokenKind.Quoted))
                    return first is not ('\'' or '$');
                return Is(index, SqlTokenKind.Word) && (char.IsLetter(first) || first == '_')
                    && !IsWord(index, "NULL") && !IsWord(index, "TRUE") && !IsWord(index, "FALSE")
                    && !IsParameterName(index)
                    // N'...' や DATE '...' のリテラルと、名前付き引数 (min => 1) の名前。
                    && !Is(index + 1, SqlTokenKind.Quoted)
                    && !(IsSymbol(index + 1, '=') && IsSymbol(index + 2, '>') && FollowsWithoutSpace(index + 2));
            }

            // 引数で行の値を参照しない関数 (RAND()、 randomblob(1)、 random(@min, @max) など) の名前か。
            // A IN (1, 2) や AND (@a = 1) のように、値を書く位置の括弧は、関数の引数ではない。 CAST(A AS DECIMAL(10, 2)) の型も、関数ではない。
            bool IsFunctionWithoutColumn(int nameIndex)
            {
                if (!(Is(nameIndex, SqlTokenKind.Word) || Is(nameIndex, SqlTokenKind.Quoted))
                    || !IsOpenRoundParenthesis(nameIndex + 1) || IsOperandStart(nameIndex + 1) || IsWord(nameIndex - 1, "AS"))
                    return false;
                int depth = 0;
                for (int i = nameIndex + 1; i < _tokens.Count; i++)
                {
                    if (Is(i, SqlTokenKind.OpenParenthesis))
                        depth++;
                    else if (Is(i, SqlTokenKind.CloseParenthesis) && --depth == 0)
                        return true;
                    else if (RefersToRow(i))
                        return false;
                }
                return false;
            }

            // 名前のないパラメーターの ? か。
            // IsQuestionMarkParameter は、 SIMILAR TO ? のように判定できない位置の ? を jsonb の演算子とみなす。
            // 位置指定では ? がすべてパラメーターのため、別の値の WHEN 句を同じ条件と誤認しないよう、位置によらずパラメーターとする。
            bool IsUnnamedParameter(int index)
                => IsSymbol(index, '?')
                    && (_bindingMode == ParameterBindingMode.Positional || (IsQuestionMarkParameter(index) && !IsParameterName(index + 1)));

            // 同じ字面でも、 WHEN 句ごとに別の値になることがある条件か。
            // 名前のない ? と OraclePositional の :p には、出てくる順に別の値が割り当てられる。 MySQL のユーザー変数への代入 (@r := @r + 1) は、評価するたびに変数の値を変える。
            // 引数に列のない関数は、値の変わらない関数ならどの行でも同じ値になり、条件に書く意味がほとんどないため、乱数のように値の変わる関数とみなす。
            // Oracle の DBMS_RANDOM.VALUE は、括弧を付けずに書けるため、名前 (SYS.DBMS_RANDOM のように修飾したものを含む) で判定する。後に . がなければ、パラメーター (:DBMS_RANDOM) か列。
            bool MayDifferEachTime(int start, int end)
            {
                for (int i = start; i < end; i++)
                {
                    if (IsUnnamedParameter(i) || (IsSymbol(i, ':') && _bindingMode == ParameterBindingMode.OraclePositional)
                        || (IsSymbol(i, ':') && IsSymbol(i + 1, '=') && FollowsWithoutSpace(i + 1))
                        || (MatchesText(_tokens[i], "DBMS_RANDOM") && IsSymbol(i + 1, '.')) || IsFunctionWithoutColumn(i))
                        return true;
                }
                return false;
            }

            // 空白とコメントの違いを無視して比べられるよう、字句を空白で区切った文字列にする。
            string GetNormalizedText(int start, int end)
            {
                var builder = new StringBuilder();
                for (int i = start; i < end; i++)
                    builder.Append(_commandText, _tokens[i].Start, _tokens[i].Length).Append(' ');
                return builder.ToString();
            }

            // 後の条件を満たす数値が、すべて前の条件も満たすか (S >= 60 と S >= 80 など)。
            static bool Includes(NormalizedCondition earlier, NormalizedCondition later)
            {
                if (earlier.Left != later.Left || earlier.Literal is not decimal x || later.Literal is not decimal y)
                    return false;
                if (x == y)
                {
                    return earlier.Operator == later.Operator || earlier.Operator switch
                    {
                        "<=" => later.Operator is "<" or "=",
                        ">=" => later.Operator is ">" or "=",
                        "<>" => later.Operator is "<" or ">",
                        _ => false,
                    };
                }
                return x < y
                    ? earlier.Operator is ">" or ">=" or "<>" && later.Operator is ">" or ">=" or "="
                    : earlier.Operator is "<" or "<=" or "<>" && later.Operator is "<" or "<=" or "=";
            }

            // start から end の前までに条件を書いた WHEN 句が、同じ CASE の前の WHEN 句のために選ばれないか。
            bool IsUnreachable(CaseLevel level, int start, int end)
            {
                if (MayDifferEachTime(start, end))
                    return false;
                if (!level.ConditionTexts.Add(GetNormalizedText(start, end)))
                    return true;

                // 単純 CASE の WHEN は値のため、範囲を比べない。
                int index = start;
                if (level.IsSimpleCase || !TryReadSimpleCondition(ref index, out var condition) || index != end || condition.Literal is not decimal)
                    return false;
                foreach (var range in level.Ranges)
                {
                    if (Includes(range, condition))
                        return true;
                }
                // = はほかの範囲を含まないため、比べる相手に加えない (Id = 1、 Id = 2、 ... と多くの WHEN 句が並んでも、総当たりで比べずに済む)。
                if (condition.Operator != "=")
                    level.Ranges.Add(condition);
                return false;
            }

            // 括弧の中など、 CASE の直下でない段は null。
            CaseLevel? level = null;
            var outer = new Stack<CaseLevel?>();
            for (int i = 0; i < _tokens.Count; i++)
            {
                switch (_tokens[i].Kind)
                {
                    case SqlTokenKind.OpenParenthesis:
                        outer.Push(level);
                        level = null;
                        break;
                    case SqlTokenKind.CloseParenthesis when outer.Count > 0:
                        level = outer.Pop();
                        break;
                    case SqlTokenKind.Semicolon:
                        outer.Clear();
                        level = null;
                        break;
                    case SqlTokenKind.Word:
                        if (IsWord(i, "CASE"))
                        {
                            outer.Push(level);
                            level = new CaseLevel(isSimpleCase: !IsWord(i + 1, "WHEN"));
                        }
                        else if (level is null)
                        {
                            break;
                        }
                        else if (IsWord(i, "WHEN"))
                        {
                            level.ConditionIndex = i + 1;
                        }
                        else if (IsWord(i, "THEN"))
                        {
                            if (IsUnreachable(level, level.ConditionIndex, i))
                                return true;
                        }
                        else if (IsEndKeyword(i))
                        {
                            level = outer.Pop();
                        }
                        break;
                }
            }
            return false;
        }

        // 選ばれない WHEN 句の検出で、 CASE の段ごとに持つ状態。
        private sealed class CaseLevel(bool isSimpleCase)
        {
            // 単純 CASE (CASE expr WHEN ...) か。単純 CASE の WHEN は値であり条件ではない。
            public bool IsSimpleCase { get; } = isSimpleCase;

            // 最後に読んだ WHEN の直後の位置。
            public int ConditionIndex { get; set; }

            // それまでの WHEN 句の条件。
            public HashSet<string> ConditionTexts { get; } = new(StringComparer.Ordinal);

            // それまでの WHEN 句のうち、列を数値リテラルと比べて範囲を表す条件。
            public List<NormalizedCondition> Ranges { get; } = [];
        }
    }
}
#endif
