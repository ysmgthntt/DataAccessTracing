namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides details about a command text issue.
    /// </summary>
    // 実験中
    internal sealed class CommandTextIssueDetails
    {
        /// <summary>
        /// Gets information about the command execution associated with the command text issue.
        /// </summary>
        public CommandExecutionInfo ExecutionInfo { get; }

        /// <summary>
        /// Gets the issue found in the command text.
        /// </summary>
        public CommandTextIssue Reason { get; }

        internal CommandTextIssueDetails(CommandExecutionInfo info, CommandTextIssue reason)
        {
            ExecutionInfo = info;
            Reason = reason;
        }
    }
}
