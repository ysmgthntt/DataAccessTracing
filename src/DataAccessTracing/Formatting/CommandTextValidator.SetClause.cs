#if COMMAND_TEXT_VALIDATION
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // UPDATE の SET 句を終わらせる語。 UPDATE、 OUTPUT、 IF、 WHILE は別に処理する (OUTPUT などは列名 SET Output = 1 ... と区別するため)。
        // CASE の中は別の段になるため、 ELSE は SQL Server の IF ... ELSE の ELSE。
        private static readonly string[] s_setClauseEndWords = ["WHERE", "FROM", "WHEN", "RETURNING", "SELECT", "INSERT", "DELETE", "MERGE", "ELSE"];

        // 列名にもできる (SQLite、 Oracle) が、修飾も引用もせずに値として書くと、列ではなく現在の日時になる語。
        private static readonly string[] s_currentDateTimeWords = ["CURRENT_DATE", "CURRENT_TIME", "CURRENT_TIMESTAMP", "LOCALTIMESTAMP", "SYSTIMESTAMP"];

        // 囲めば列名にできる ([User] など) が、修飾も引用もせずに値として書くと、列ではなく関数などの値になるデータベースがある語。
        // 囲まずに列名にできるデータベース (MySQL の User など) では列のこともあるため、代入先が囲まれている場合だけ、列ではないとみなす。
        // CASE は、 [CASE] = CASE WHEN ... の WHEN を、代入の終わりと間違えないために含む。
        private static readonly string[] s_reservedValueWords =
            ["DEFAULT", "CASE", "USER", "CURRENT_USER", "SESSION_USER", "SYSTEM_USER", "CURRENT_ROLE", "CURRENT_CATALOG", "CURRENT_SCHEMA",
             "LOCALTIME", "SYSDATE", "SESSIONTIMEZONE", "DBTIMEZONE", "UTC_DATE", "UTC_TIME", "UTC_TIMESTAMP", "UID", "ROWNUM"];

        // UPDATE 文の SET 句の中の、括弧の外の AND、同じ列への複数回の代入、自分自身への代入を検出する。
        private IEnumerable<CommandTextIssue> FindSetClauseProblems()
        {
            // ON DUPLICATE KEY UPDATE は先に判定済みのため、 KEY の直後の UPDATE (FOR NO KEY UPDATE) も除外できる。
            bool IsNonRowUpdate(int index)
                => Is(index - 1, SqlTokenKind.Comma)
                    || (IsWord(index - 1, "ON") && !IsOnOfSetNocountOn(index - 1))
                    || IsWord(index - 1, "FOR")
                    || IsWord(index - 1, "KEY")
                    || IsWord(index - 1, "OF")
                    || IsWord(index - 1, "AFTER")
                    || IsWord(index - 1, "BEFORE")
                    || IsWord(index - 1, "GRANT")
                    || IsWord(index - 1, "REVOKE")
                    || IsWord(index - 1, "DENY")
                    || IsUpdateStatistics(index)
                    || IsWord(index + 1, "AS");

            bool IsOnDuplicateKeyUpdate(int index)
                => IsWord(index - 1, "KEY") && IsWord(index - 2, "DUPLICATE") && IsWord(index - 3, "ON");

            // ON CONFLICT ... DO UPDATE SET の SET か。
            bool IsSetOfDoUpdate(int index)
                => IsWord(index - 1, "UPDATE") && IsWord(index - 2, "DO");

            // IS [NOT] DISTINCT FROM の FROM と、結合ヒントの MERGE (LEFT MERGE JOIN) は、 SET 句の終わりではない。
            bool IsSetClauseEndWord(int index)
                => IsAnyWord(index, s_setClauseEndWords)
                    && !IsFromOfDistinctFrom(index)
                    && !IsMergeJoinHint(index);

            // 代入演算子 (=、または SQL Server の複合代入 += -= *= /= %= &= ^= |=) か。
            // == や => の一部は代入演算子とみなさない。
            bool IsAssignmentOperator(int index)
                => (IsSymbol(index, '=')
                        && !(Is(index + 1, SqlTokenKind.Other) && FollowsWithoutSpace(index + 1) && _commandText[_tokens[index + 1].Start] is '=' or '>'))
                    || (Is(index, SqlTokenKind.Other)
                        && _commandText[_tokens[index].Start] is '+' or '-' or '*' or '/' or '%' or '&' or '^' or '|'
                        && IsSymbol(index + 1, '=')
                        && FollowsWithoutSpace(index + 1));

            // 代入先の列名 (T.A や T.[A] を含む) を読む。 @x や $1 のような変数・パラメーターと、 :x や ?x の名前付きパラメーターは除く。
            bool TryReadColumnReference(ref int index, out string column)
            {
                column = "";
                if (index < _tokens.Count && _commandText[_tokens[index].Start] is '@' or '$' or ':' or '?')
                    return false;
                return TryReadReference(ref index, out column);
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

            // 代入する値が、代入先と同じ列だけか (Name = Name)。囲みの違い ([Name] = Name) は、同じ列とみなす。
            // A = A + 1 のように続きがある式と、 A += A のような複合代入は除く。
            bool IsSelfAssignment(int columnIndex, int operatorIndex)
            {
                int valueIndex = operatorIndex + 1;
                int endIndex = valueIndex;
                if (!IsSymbol(operatorIndex, '=') || IsReservedValue(columnIndex, valueIndex) || MayBeStringLiteral(columnIndex, valueIndex)
                    || !TryReadColumnReference(ref endIndex, out _) || !IsEndOfAssignment(endIndex)
                    || endIndex - valueIndex != operatorIndex - columnIndex)
                    return false;

                // 囲みの中の . ([A.B]) を修飾の区切りと混同しないよう、字句ごとに比べる。
                for (int offset = 0; columnIndex + offset < operatorIndex; offset++)
                {
                    if (GetUnquotedName(columnIndex + offset) != GetUnquotedName(valueIndex + offset))
                        return false;
                }
                return true;
            }

            // 代入する値が、同じ名前の列があっても、列ではなく現在の日時や関数などの値になる語か。
            bool IsReservedValue(int columnIndex, int valueIndex)
                => !IsQualifierSeparator(valueIndex + 1)
                    && (IsAnyWord(valueIndex, s_currentDateTimeWords)
                        || (Is(columnIndex, SqlTokenKind.Quoted) && IsAnyWord(valueIndex, s_reservedValueWords)));

            // 代入する値の "Name" が、列ではなく文字列かもしれないか (MySQL の既定の設定では文字列になる)。
            // 代入先も " で囲まれているか、修飾されていれば ("T".Name)、文字列としては構文エラーになるため、列と分かる。
            bool MayBeStringLiteral(int columnIndex, int valueIndex)
                => IsDoubleQuoted(valueIndex) && !IsQualifierSeparator(valueIndex + 1) && !IsDoubleQuoted(columnIndex);

            bool IsDoubleQuoted(int index)
                => Is(index, SqlTokenKind.Quoted) && _commandText[_tokens[index].Start] == '"';

            // A AND B や A COLLATE X のように式が続く語と区別するため、句や文の始まりの語だけを代入の終わりとする。
            bool IsEndOfAssignment(int index)
                => index >= _tokens.Count
                    || _tokens[index].Kind is SqlTokenKind.Comma or SqlTokenKind.Semicolon or SqlTokenKind.CloseParenthesis
                    || IsConditionClauseWord(index)
                    || IsOtherClauseWord(index)
                    || IsWord(index, "OUTPUT");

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

            Stack<SetClauseLevel>? outer = null;
            var level = SetClauseLevel.Outside;
            for (int i = 0; i < _tokens.Count; i++)
            {
                // End や Output のように、キーワードと同じ名前の列もあるため、語の判定より先に読む。
                if (i == level.ColumnIndex && TryReadAssignedColumn(ref i, out string assignedColumn))
                {
                    if (!level.TryAddAssignedColumn(assignedColumn))
                        yield return CommandTextIssue.DuplicateColumnInSetClause;
                    if (!level.IsInUpsert && IsSelfAssignment(level.ColumnIndex, i + 1))
                        yield return CommandTextIssue.SelfAssignmentInSetClause;
                    continue;
                }

                switch (_tokens[i].Kind)
                {
                    case SqlTokenKind.OpenParenthesis:
                        if (i == level.ColumnIndex && IsOpenRoundParenthesis(i)
                            && TryReadColumnTuple(i, out var tupleColumns, out int closeIndex))
                        {
                            foreach (var column in tupleColumns)
                            {
                                if (!level.TryAddAssignedColumn(column))
                                    yield return CommandTextIssue.DuplicateColumnInSetClause;
                            }
                            i = closeIndex;
                        }
                        else
                        {
                            (outer ??= new()).Push(level);
                            level = SetClauseLevel.Outside;
                        }
                        break;
                    case SqlTokenKind.CloseParenthesis when outer is { Count: > 0 }:
                        level = outer.Pop();
                        break;
                    case SqlTokenKind.Semicolon:
                        outer?.Clear();
                        level = SetClauseLevel.Outside;
                        break;
                    case SqlTokenKind.Comma:
                        if (level.IsInSet)
                            level.ColumnIndex = i + 1;
                        break;
                    case SqlTokenKind.Word:
                        if (IsWord(i, "CASE"))
                        {
                            (outer ??= new()).Push(level);
                            level = SetClauseLevel.Outside;
                        }
                        else if (IsEndKeyword(i))
                        {
                            if (outer is { Count: > 0 })
                                level = outer.Pop();
                        }
                        else if (IsWord(i, "UPDATE"))
                        {
                            if (IsOnDuplicateKeyUpdate(i))
                                level = new SetClauseLevel(isInSet: true, isInUpsert: true, columnIndex: i + 1);
                            else if (!IsNonRowUpdate(i))
                                level = new SetClauseLevel(isInUpdate: true);
                        }
                        else if (IsWord(i, "SET"))
                        {
                            if (level.IsInUpdate)
                                level = new SetClauseLevel(isInSet: true, isInUpsert: IsSetOfDoUpdate(i), columnIndex: i + 1);
                        }
                        else if (IsSetClauseEndWord(i)
                            || (level.IsInSet && i != level.ColumnIndex && (IsControlFlowStatement(i) || (!Is(i - 1, SqlTokenKind.Other) && IsWord(i, "OUTPUT")))))
                        {
                            level = SetClauseLevel.Outside;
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
                                    yield return CommandTextIssue.AndInSetClause;
                            }
                        }
                        break;
                }
            }
        }

        // UPDATE の SET 句の検証 (AND、同じ列への重複代入、自分自身への代入) で、括弧や CASE の段ごとに持つ状態。
        private struct SetClauseLevel(bool isInUpdate = false, bool isInSet = false, bool isInUpsert = false, int columnIndex = -1)
        {
            // SET 句の外。構造体の new SetClauseLevel() は引数の既定値を使わず、 ColumnIndex が -1 ではなく 0 になるため、代わりにこれを使う。
            public static SetClauseLevel Outside { get; } = new(isInUpdate: false, isInSet: false, columnIndex: -1);

            private HashSet<string>? _assignedColumns;

            public bool IsInUpdate { get; } = isInUpdate;

            public bool IsInSet { get; } = isInSet;

            // 重複した行の更新 (ON DUPLICATE KEY UPDATE、 ON CONFLICT ... DO UPDATE SET) の代入の中か。
            // 行を変えずに残すために Id = Id と書くことがあるため、自分自身への代入を検出しない。
            public bool IsInUpsert { get; } = isInUpsert;

            // BETWEEN の後で、対になる AND をまだ読んでいないか。
            public bool IsInBetween { get; set; }

            // SET 句の中で、代入先の列名が来るトークンの位置 (SET や括弧の外のカンマの直後)。該当しない場合は -1。
            public int ColumnIndex { get; set; } = columnIndex;

            public bool TryAddAssignedColumn(string column)
                => (_assignedColumns ??= new HashSet<string>(StringComparer.Ordinal)).Add(column);
        }
    }
}
#endif
