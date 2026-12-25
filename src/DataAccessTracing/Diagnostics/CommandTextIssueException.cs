#if COMMAND_TEXT_VALIDATION
namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Represents an exception that occurs when an issue is found in a command text.
    /// </summary>
    // 実験中
    internal sealed class CommandTextIssueException : DataAccessTracingException
    {
        private readonly CommandTextIssueDetails _details;

        /// <summary>
        /// Gets information about the command execution associated with the command text issue.
        /// </summary>
        public CommandExecutionInfo ExecutionInfo => _details.ExecutionInfo;

        /// <summary>
        /// Gets the issue found in the command text.
        /// </summary>
        public CommandTextIssue Reason => _details.Reason;

        /// <summary>
        /// Initializes a new instance of the <see cref="CommandTextIssueException"/> class.
        /// </summary>
        /// <param name="details">Details about the command text issue.</param>
        /// <remarks>
        /// The message contains the reason and the <see cref="CommandExecutionInfo.CommandTextHash"/>. It does not contain the command text, which may contain sensitive information.
        /// </remarks>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0290")]
        public CommandTextIssueException(CommandTextIssueDetails details)
            : base(CreateMessage(details))
        {
            _details = details;
        }

        internal static string CreateMessage(CommandTextIssueDetails details)
        {
            // base のコンストラクターにメッセージを渡すため、null チェックもここで行う (InvalidParameterException と同じ)。
            ArgumentNullException.ThrowIfNull(details);

            var message = details.Reason switch
            {
                CommandTextIssue.AlwaysTrueCondition => "A condition is always true.",
                CommandTextIssue.LiteralUsedAsCondition => "A literal is used alone as a condition after AND or OR, such as A = 1 OR 2, so it is not compared with the column. Use IN, or compare the column with each value.",
                CommandTextIssue.SelfComparison => "A condition compares the same column or parameter.",
                CommandTextIssue.DuplicateCondition => "A condition is repeated, such as A = 1 AND A = 1.",
                CommandTextIssue.ContradictoryCondition => "Conditions joined by AND contradict each other, such as A = 1 AND A = 2.",
                CommandTextIssue.NotEqualJoinedByOr => "Conditions joined by OR compare the same column or parameter with different values using <>, such as A <> 1 OR A <> 2, and are true for any value except NULL. Use AND or NOT IN instead.",
                CommandTextIssue.MixedAndOrWithoutParentheses => "A condition mixes AND and OR without parentheses. Add parentheses to make the order of evaluation clear.",
                CommandTextIssue.ChainedComparison => "Comparisons are chained, such as 1 < A < 10, so the result of the first comparison is compared with the last value. Join two comparisons with AND instead.",
                CommandTextIssue.MissingCommaInList => "String literals in an IN list are not separated by a comma, such as IN ('a' 'b'), and some databases join them into one value. Add the missing comma.",
                CommandTextIssue.NullComparison => "A condition compares a value with NULL using a comparison operator, IN / NOT IN, or CASE ... WHEN NULL. Use IS NULL or IS NOT NULL instead.",
                CommandTextIssue.JoinConditionWithoutJoinedTable => "The ON clause of a join does not refer to the joined table, such as JOIN V ON T.Id = U.TId. Check the table names and aliases in the condition.",
                CommandTextIssue.UnreachableWhenClause => "A WHEN clause of a CASE expression is never reached because an earlier WHEN clause always matches first, such as WHEN A >= 60 followed by WHEN A >= 80. Check the conditions and their order.",
                CommandTextIssue.MissingWhereClause => "An UPDATE or DELETE statement has no WHERE clause.",
                CommandTextIssue.AndInSetClause => "A SET clause of an UPDATE statement contains AND outside parentheses. Use a comma to separate assignments, or wrap a boolean expression in parentheses.",
                CommandTextIssue.DuplicateColumnInSetClause => "A SET clause of an UPDATE statement assigns the same column more than once.",
                CommandTextIssue.SelfAssignmentInSetClause => "A SET clause of an UPDATE statement assigns a column to itself, such as Name = Name, which does not change the value. Check whether the prefix of a parameter (such as @) is missing.",
                CommandTextIssue.StringLiteralInOrderOrGroupByClause => "An ORDER BY or GROUP BY clause contains a standalone string literal. Use a column name instead of a single-quoted string.",
                CommandTextIssue.ParameterInOrderOrGroupByClause => "An ORDER BY or GROUP BY clause contains a standalone parameter, which is treated as a value, not as a column name. Write the column name in the command text instead.",
                CommandTextIssue.OffsetWithoutOrderByClause => "A query skips rows with OFFSET but has no ORDER BY clause, so the order of the rows is not determined and pages may overlap or miss rows. Add an ORDER BY clause.",
                CommandTextIssue.ParameterInStringLiteral => "A parameter name appears only inside a string literal, such as '@name' or '%@name%', so the value of the parameter is not used. Move the parameter outside the quotes.",
                CommandTextIssue.ParameterInComment => "A parameter name appears only inside a comment, such as FROM T -- all rows WHERE Id = @id, so the clause or condition after -- is ignored and the value of the parameter is not used. Check whether a line break is missing after the comment.",
                _ => $"A command text issue was detected ({details.Reason}).",
            };
            // ValidationSuppressedCommandTextHashes に指定するハッシュ。
            return $"{message} (CommandText hash: {details.ExecutionInfo.CommandTextHash})";
        }
    }
}
#endif
