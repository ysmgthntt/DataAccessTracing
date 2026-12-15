namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Represents an exception that occurs when a problematic command text is detected.
    /// </summary>
    // 実験中
    internal sealed class ProblematicCommandTextException : DataAccessTracingException
    {
        private readonly ProblematicCommandTextDetails _details;

        /// <summary>
        /// Gets information about the command execution associated with the problematic command text.
        /// </summary>
        public CommandExecutionInfo ExecutionInfo => _details.ExecutionInfo;

        /// <summary>
        /// Gets the reason why the command text was detected as problematic.
        /// </summary>
        public ProblematicCommandTextReason Reason => _details.Reason;

        /// <summary>
        /// Initializes a new instance of the <see cref="ProblematicCommandTextException"/> class.
        /// </summary>
        /// <param name="details">Details about the problematic command text.</param>
        /// <remarks>
        /// The message contains the reason and the <see cref="CommandExecutionInfo.CommandTextHash"/>. It does not contain the command text, which may contain sensitive information.
        /// </remarks>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0290")]
        public ProblematicCommandTextException(ProblematicCommandTextDetails details)
            : base(CreateMessage(details))
        {
            _details = details;
        }

        internal static string CreateMessage(ProblematicCommandTextDetails details)
        {
            // base のコンストラクターにメッセージを渡すため、null チェックもここで行う (InvalidParameterException と同じ)。
            ArgumentNullException.ThrowIfNull(details);

            var message = details.Reason switch
            {
                ProblematicCommandTextReason.AlwaysTrueCondition => "A condition is always true.",
                ProblematicCommandTextReason.SelfComparison => "A condition compares the same column or parameter.",
                ProblematicCommandTextReason.DuplicateCondition => "A condition is repeated, such as A = 1 AND A = 1.",
                ProblematicCommandTextReason.ContradictoryCondition => "Conditions joined by AND contradict each other, such as A = 1 AND A = 2, and are never true.",
                ProblematicCommandTextReason.MixedAndOr => "A condition mixes AND and OR without parentheses. Add parentheses to make the order of evaluation clear.",
                ProblematicCommandTextReason.NullComparison => "A condition compares a value with NULL using a comparison operator, IN / NOT IN, or CASE ... WHEN NULL. Use IS NULL or IS NOT NULL instead.",
                ProblematicCommandTextReason.MissingWhereClause => "An UPDATE or DELETE statement has no WHERE clause.",
                ProblematicCommandTextReason.AndInSetClause => "A SET clause of an UPDATE statement contains AND outside parentheses. Use a comma to separate assignments, or wrap a boolean expression in parentheses.",
                ProblematicCommandTextReason.DuplicateColumnInSetClause => "A SET clause of an UPDATE statement assigns the same column more than once.",
                ProblematicCommandTextReason.StringLiteralInOrderOrGroupBy => "An ORDER BY or GROUP BY clause contains a standalone string literal. Use a column name instead of a single-quoted string.",
                ProblematicCommandTextReason.LiteralInsteadOfParameter => "The command text has the same shape as an earlier command but different literal values. Use parameters instead of embedding values.",
                _ => $"A problematic command text was detected ({details.Reason}).",
            };
            // ValidationSuppressedCommandTextHashes に指定するハッシュ。
            return $"{message} (CommandText hash: {details.ExecutionInfo.CommandTextHash})";
        }
    }
}
