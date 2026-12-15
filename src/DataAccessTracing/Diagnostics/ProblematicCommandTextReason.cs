namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Specifies the reason why a command text is considered problematic.
    /// </summary>
    // 実験中
    // メンバーは対象の句ごとにまとめ、 CommandTextValidator.Validate で検査する順に並べる (同じ走査で見つかる理由は、見つけた順に返す)。
    // 新しい理由は末尾に足さず、対象の句のまとまりの中で、検査する順に合う位置に追加する (Validate の呼び出し順も合わせる)。
    // 並べ替えや途中への追加は値が変わるため、 internal の間だけ行う。 public にした後は末尾にだけ追加し、このコメントも直す。
    internal enum ProblematicCommandTextReason
    {
        // ---- 条件を書く句 (WHERE / HAVING / ON / WHEN) ----
        /// <summary>
        /// A condition in a WHERE, HAVING, ON or WHEN clause is always true, such as <c>1 = 1</c>, <c>2 &gt; 1</c> or <c>TRUE</c>.
        /// </summary>
        /// <remarks>
        /// The ON clause of a join whose whole condition is always true, such as <c>LEFT JOIN LATERAL (...) X ON TRUE</c>, is not reported.
        /// The ON clause of a MERGE statement is reported, because such a condition matches every target row.
        /// </remarks>
        AlwaysTrueCondition,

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
        /// Conditions that mix AND and OR without parentheses are reported as <see cref="MixedAndOr"/> instead.
        /// </remarks>
        DuplicateCondition,

        /// <summary>
        /// Conditions joined by AND in a WHERE, HAVING, ON or WHEN clause contradict each other, such as <c>A = 1 AND A = 2</c> or <c>A IS NULL AND A IS NOT NULL</c>.
        /// </summary>
        /// <remarks>
        /// Such conditions are never true. Only conditions within the same parentheses are compared.
        /// </remarks>
        ContradictoryCondition,

        /// <summary>
        /// A condition in a WHERE, HAVING, ON or WHEN clause mixes AND and OR at the same level without parentheses, such as <c>A = 1 AND B = 2 OR C = 3</c>.
        /// </summary>
        /// <remarks>
        /// AND is evaluated before OR, so the condition may not mean what was intended. Add parentheses to make the order clear.
        /// The AND of <c>BETWEEN ... AND</c> is not counted.
        /// Handle this reason in a custom trace handler if this rule is not used.
        /// </remarks>
        MixedAndOr,

        /// <summary>
        /// A condition in a WHERE, HAVING, ON or WHEN clause compares a value with <c>NULL</c> using a comparison operator (such as <c>A = NULL</c>), an <c>IN</c> / <c>NOT IN</c> list containing <c>NULL</c>, or <c>CASE ... WHEN NULL</c>.
        /// </summary>
        /// <remarks>
        /// Such a comparison is never true, <c>WHEN NULL</c> and <c>NULL</c> in <c>IN</c> never match, and <c>NOT IN</c> with <c>NULL</c> is never true.
        /// Use <c>IS NULL</c> or <c>IS NOT NULL</c> instead.
        /// </remarks>
        NullComparison,

        // ---- UPDATE / DELETE 文 ----
        /// <summary>
        /// An UPDATE or DELETE statement has no WHERE clause, so all rows may be affected.
        /// </summary>
        /// <remarks>
        /// Statements whose rows are limited by an inner join condition (<c>INNER JOIN ... ON</c>) are not reported.
        /// Statements with only outer join conditions (<c>LEFT</c> / <c>RIGHT</c> / <c>FULL JOIN</c>) are reported, even if the join limits the rows of the target table.
        /// Handle this reason in a custom trace handler if all rows are intentionally updated or deleted.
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

        // ---- ORDER BY / GROUP BY 句 ----
        /// <summary>
        /// An ORDER BY or GROUP BY clause contains a standalone string literal,
        /// such as <c>ORDER BY 'CreatedAt' DESC</c>.
        /// </summary>
        /// <remarks>
        /// Some databases treat the literal as a constant expression.
        /// The named column then has no effect on sorting or grouping.
        /// </remarks>
        StringLiteralInOrderOrGroupBy,

        // ---- 実行をまたぐ検査 ----
        // CommandTextValidator.Validate の後に検査する。
        /// <summary>
        /// A command has the same shape as an earlier command, with literals replaced by placeholders, but different literal values,
        /// such as <c>WHERE Id = 1</c> and then <c>WHERE Id = 2</c>. Values are likely embedded instead of passed as parameters.
        /// </summary>
        /// <remarks>
        /// This is detected across executions, so a literal that always has the same value, such as <c>Status = 'A'</c>, is not reported.
        /// Command text that embeds different constants from code is also reported. Suppress it by caller method;
        /// a CommandText hash suppresses only executions with that exact text, so it cannot suppress the whole shape because the hash changes with each literal value.
        /// </remarks>
        LiteralInsteadOfParameter,
    }
}
