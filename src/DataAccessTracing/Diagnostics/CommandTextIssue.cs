namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Specifies the issue found in a command text.
    /// </summary>
    // 実験中
    // メンバーは対象の句ごとにまとめ、 CommandTextValidator.Validate で検査する順に並べる (同じ走査で見つかる理由は、見つけた順に返す)。
    // 新しい理由は末尾に足さず、対象の句のまとまりの中で、検査する順に合う位置に追加する (Validate の呼び出し順も合わせる)。
    // 並べ替えや途中への追加は値が変わるため、 internal の間だけ行う。 public にした後は末尾にだけ追加し、このコメントも直す。
    internal enum CommandTextIssue
    {
        // ---- 条件を書く句 (WHERE / HAVING / ON / WHEN) ----
        /// <summary>
        /// A condition in a WHERE, HAVING, ON or WHEN clause is always true, such as <c>1 = 1</c>, <c>2 &gt; 1</c> or <c>TRUE</c>.
        /// </summary>
        /// <remarks>
        /// The ON clause of a join whose whole condition is always true, such as <c>LEFT JOIN LATERAL (...) X ON TRUE</c>, is not reported.
        /// The ON clause of a MERGE statement is reported, because such a condition matches every target row.
        /// A nonzero number used alone as the first condition of a clause, such as <c>WHERE 1</c>, is also reported.
        /// </remarks>
        AlwaysTrueCondition,

        /// <summary>
        /// A number or string literal is used alone as a condition after AND or OR, such as <c>A = 1 OR 2</c> or <c>N = 'a' OR 'b'</c>.
        /// </summary>
        /// <remarks>
        /// The literal is not compared with the column. Use <c>IN</c>, or compare the column with each value.
        /// In databases that accept such a condition (such as MySQL and SQLite), a nonzero number is always true and most strings are false.
        /// </remarks>
        LiteralUsedAsCondition,

        /// <summary>
        /// A condition in a WHERE, HAVING, ON or WHEN clause compares the same column or parameter, such as <c>A = A</c> or <c>@p = @p</c>.
        /// </summary>
        /// <remarks>
        /// Such a condition is not always true because it is not true when the value is <c>NULL</c>.
        /// </remarks>
        SelfComparison,

        /// <summary>
        /// A condition in a WHERE, HAVING, ON or WHEN clause is repeated, such as <c>A = 1 AND A = 1</c> or <c>A = @a OR A = @a</c>.
        /// </summary>
        /// <remarks>
        /// Only conditions joined by the same operator (all AND or all OR) within the same parentheses are compared.
        /// Conditions that mix AND and OR without parentheses are reported as <see cref="MixedAndOrWithoutParentheses"/> instead.
        /// </remarks>
        DuplicateCondition,

        /// <summary>
        /// Conditions joined by AND in a WHERE, HAVING, ON or WHEN clause contradict each other, such as <c>A = 1 AND A = 2</c>, <c>A &gt; 10 AND A &lt; 5</c> or <c>A = 1 AND A IS NULL</c>.
        /// </summary>
        /// <remarks>
        /// Such conditions are never true, except that ranges can match when the database compares the column as text, such as a <c>TEXT</c> column in SQLite.
        /// Only conditions within the same parentheses are compared.
        /// Ranges are compared only for numeric literals, because the order of strings depends on the collation.
        /// </remarks>
        ContradictoryCondition,

        /// <summary>
        /// Conditions joined by OR in a WHERE, HAVING, ON or WHEN clause compare the same column or parameter with different values using <c>&lt;&gt;</c>, such as <c>A &lt;&gt; 1 OR A &lt;&gt; 2</c>.
        /// </summary>
        /// <remarks>
        /// Such conditions are true for any value except <c>NULL</c>. Use AND or <c>NOT IN</c> to exclude all of the values.
        /// Only comparisons with literals are checked, and only within the same parentheses.
        /// </remarks>
        NotEqualJoinedByOr,

        /// <summary>
        /// A condition in a WHERE, HAVING, ON or WHEN clause mixes AND and OR at the same level without parentheses, such as <c>A = 1 AND B = 2 OR C = 3</c>.
        /// </summary>
        /// <remarks>
        /// AND is evaluated before OR, so the condition may not mean what was intended. Add parentheses to make the order clear.
        /// The AND of <c>BETWEEN ... AND</c> is not counted.
        /// If this rule is not used, add it to <see cref="DataAccessTracingOptions.ValidationSuppressedCommandTextIssues"/>.
        /// </remarks>
        MixedAndOrWithoutParentheses,

        /// <summary>
        /// Comparisons are chained in a WHERE, HAVING, ON or WHEN clause, such as <c>1 &lt; A &lt; 10</c>.
        /// </summary>
        /// <remarks>
        /// In databases that accept this (such as MySQL and SQLite), the result of the first comparison (1 or 0) is compared with the last value.
        /// Join two comparisons with AND instead.
        /// Comparisons in parentheses, such as <c>(A = 1) = (B = 1)</c>, are not reported.
        /// </remarks>
        ChainedComparison,

        /// <summary>
        /// String literals in an <c>IN</c> or <c>NOT IN</c> list are not separated by a comma, such as <c>IN ('a' 'b', 'c')</c>.
        /// </summary>
        /// <remarks>
        /// MySQL joins such literals into one value (<c>'ab'</c>). PostgreSQL does the same if there is a line break between them.
        /// </remarks>
        MissingCommaInList,

        /// <summary>
        /// A condition in a WHERE, HAVING, ON or WHEN clause compares a value with <c>NULL</c> using a comparison operator (such as <c>A = NULL</c>), an <c>IN</c> / <c>NOT IN</c> list containing <c>NULL</c>, or <c>CASE ... WHEN NULL</c>.
        /// </summary>
        /// <remarks>
        /// Such a comparison is never true, <c>WHEN NULL</c> and <c>NULL</c> in <c>IN</c> never match, and <c>NOT IN</c> with <c>NULL</c> is never true.
        /// Use <c>IS NULL</c> or <c>IS NOT NULL</c> instead.
        /// </remarks>
        NullComparison,

        /// <summary>
        /// The ON clause of a join compares columns of other tables but never refers to the joined table, such as <c>JOIN V ON T.Id = U.TId</c>.
        /// </summary>
        /// <remarks>
        /// Unless another clause relates the joined table, each row is combined with every row of the joined table.
        /// The ON clause is not checked if it contains an unqualified column, a subquery or <c>CASE</c>, or if it does not compare columns, such as <c>ON T.Kind = 1</c>.
        /// Joins that are not a simple table or derived table, such as <c>LATERAL</c> and nested joins, are not checked either.
        /// </remarks>
        JoinConditionWithoutJoinedTable,

        /// <summary>
        /// A WHEN clause of a CASE expression is never reached because an earlier WHEN clause always matches first, such as <c>WHEN A &gt;= 60 ... WHEN A &gt;= 80</c>.
        /// </summary>
        /// <remarks>
        /// Repeated conditions, and ranges included in an earlier range, are reported. Ranges are checked only when both conditions are a single comparison with a numeric literal.
        /// Conditions with positional parameters (<c>?</c>) or functions whose arguments contain no columns, such as <c>RAND()</c>, are not checked, because their values may differ each time.
        /// </remarks>
        UnreachableWhenClause,

        // ---- UPDATE / DELETE 文 ----
        /// <summary>
        /// An UPDATE or DELETE statement has no WHERE clause, so all rows may be affected.
        /// </summary>
        /// <remarks>
        /// An inner join condition (<c>INNER JOIN ... ON</c>) is treated as a filter, even when it is always true, such as <c>ON 1 = 1</c>.
        /// Statements with only outer join conditions (<c>LEFT</c> / <c>RIGHT</c> / <c>FULL JOIN</c>) are reported, even if the join limits the rows of the target table.
        /// If all rows are intentionally updated or deleted, suppress the command with <see cref="DataAccessTracingOptions.ValidationSuppressedCommandTextHashes"/>
        /// or <see cref="DataAccessTracingOptions.ValidationSuppressedCallerMethods"/>.
        /// </remarks>
        MissingWhereClause,

        /// <summary>
        /// A SET clause of an UPDATE statement contains AND outside parentheses, such as <c>UPDATE T SET A = 1 AND B = 2 WHERE Id = @id</c>.
        /// </summary>
        /// <remarks>
        /// Assignments in a SET clause are separated by commas, not AND.
        /// Wrap a boolean expression in parentheses if assigning a boolean value is intended. The AND of <c>BETWEEN ... AND</c> is not counted.
        /// </remarks>
        AndInSetClause,

        /// <summary>
        /// A SET clause of an UPDATE statement assigns the same column more than once, such as <c>UPDATE T SET A = 1, A = 2 WHERE Id = @id</c>.
        /// </summary>
        /// <remarks>
        /// Most databases reject duplicate assignments as an error, while some (such as MySQL and SQLite) silently overwrite earlier assignments.
        /// Column names are matched as written in the command text.
        /// </remarks>
        DuplicateColumnInSetClause,

        /// <summary>
        /// A SET clause of an UPDATE statement assigns a column to itself, such as <c>UPDATE T SET Name = Name WHERE Id = @id</c>.
        /// </summary>
        /// <remarks>
        /// Such an assignment does not change the value, so the prefix of a parameter (such as <c>@</c>) may be missing.
        /// Column names are matched as written, except for quotation marks (<c>[Name] = Name</c>). <c>ON DUPLICATE KEY UPDATE</c> and <c>ON CONFLICT ... DO UPDATE</c> are not checked.
        /// If it is intended, such as to keep a timestamp column of MySQL unchanged, suppress the command with <see cref="DataAccessTracingOptions.ValidationSuppressedCommandTextHashes"/>
        /// or <see cref="DataAccessTracingOptions.ValidationSuppressedCallerMethods"/>.
        /// </remarks>
        SelfAssignmentInSetClause,

        // ---- ORDER BY / GROUP BY 句 ----
        /// <summary>
        /// An ORDER BY or GROUP BY clause contains a standalone string literal,
        /// such as <c>ORDER BY 'CreatedAt' DESC</c>.
        /// </summary>
        /// <remarks>
        /// Some databases treat the literal as a constant expression.
        /// The named column then has no effect on sorting or grouping.
        /// </remarks>
        StringLiteralInOrderOrGroupByClause,

        /// <summary>
        /// An ORDER BY or GROUP BY clause contains a standalone parameter, such as <c>ORDER BY @sort DESC</c>.
        /// </summary>
        /// <remarks>
        /// A parameter is a value, not a column name, so it has no effect on sorting or grouping, or causes an error in some databases (such as SQL Server).
        /// With MySQL, an integer parameter can work as a column position, but not when the command is prepared.
        /// The ORDER BY of a window, such as <c>OVER (ORDER BY @x)</c>, is not reported.
        /// </remarks>
        ParameterInOrderOrGroupByClause,

        /// <summary>
        /// A query skips rows with OFFSET but has no ORDER BY clause, such as <c>SELECT A FROM T LIMIT 10 OFFSET 20</c>.
        /// </summary>
        /// <remarks>
        /// The order of the rows is not determined, so pages may overlap or miss rows. <c>LIMIT 20, 10</c> is also reported, but <c>LIMIT</c> without an offset is not.
        /// <c>OFFSET 0</c> and queries limited to a single row, such as <c>LIMIT 1 OFFSET @n</c>, are not reported.
        /// A query that reads from a subquery or common table expression with ORDER BY is not reported either.
        /// </remarks>
        OffsetWithoutOrderByClause,

        // ---- パラメーター ----
        // 登録済みのパラメーターとの照合が必要なため、 CommandTextValidator.Validate ではなく CommandExecutionInspector で、ほかの理由の後に判定する。
        /// <summary>
        /// The name of a parameter appears only inside a string literal, such as <c>N = '@name'</c> or <c>N LIKE '%@name%'</c>.
        /// </summary>
        /// <remarks>
        /// A name inside a string literal is plain text, so the value of the parameter is not used, and many providers do not report an error.
        /// Only parameters added to the command are checked, and only in named mode.
        /// A parameter whose name also appears outside string literals and comments is not reported.
        /// </remarks>
        ParameterInStringLiteral,

        /// <summary>
        /// The name of a parameter appears only in text that is commented out by an earlier <c>--</c>, such as <c>FROM T -- all rows WHERE Id = @id</c>.
        /// </summary>
        /// <remarks>
        /// This usually means that a line break is missing after the comment. The clause or condition is ignored, and many databases do not report an error.
        /// Only a comment that follows other text on the same line, and has a description before a word such as WHERE or AND, is checked.
        /// A condition that is commented out on purpose, such as <c>-- AND Id = @id</c>, is not reported.
        /// Only parameters added to the command are checked, and only in named mode.
        /// </remarks>
        ParameterInComment,
    }
}
