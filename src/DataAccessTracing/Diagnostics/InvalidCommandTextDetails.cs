namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides details about an invalid command text.
    /// </summary>
    // 実験中
    internal sealed class InvalidCommandTextDetails
    {
        /// <summary>
        /// Gets information about the command execution associated with the invalid command text.
        /// </summary>
        public CommandExecutionInfo ExecutionInfo { get; }

        /// <summary>
        /// Gets the reason why the command text was detected as invalid.
        /// </summary>
        public InvalidCommandTextReason Reason { get; }

        internal InvalidCommandTextDetails(CommandExecutionInfo info, InvalidCommandTextReason reason)
        {
            ExecutionInfo = info;
            Reason = reason;
        }
    }
}
