namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Specifies the reason why a command text is considered invalid.
    /// </summary>
    public enum InvalidCommandTextReason
    {
        /// <summary>
        /// The WHERE clause starts with a fixed condition that is always true, such as <c>1 = 1</c>, <c>2 &gt; 1</c> or <c>TRUE</c>.
        /// </summary>
        AlwaysTrueCondition,

        /// <summary>
        /// The WHERE clause starts with a comparison of the same column or parameter, such as <c>A = A</c> or <c>@p = @p</c>.
        /// </summary>
        /// <remarks>
        /// Such a condition is not always true because it is not true when the value is <c>NULL</c>.
        /// </remarks>
        SelfComparison,

        /// <summary>
        /// A condition in a WHERE, HAVING, ON or WHEN clause compares a value with <c>NULL</c> using a comparison operator, such as <c>A = NULL</c>.
        /// </summary>
        /// <remarks>
        /// Such a comparison is never true. Use <c>IS NULL</c> or <c>IS NOT NULL</c> instead.
        /// </remarks>
        NullComparison,
    }
}
