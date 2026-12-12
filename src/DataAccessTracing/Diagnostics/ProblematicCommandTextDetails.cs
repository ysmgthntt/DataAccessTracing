namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides details about a problematic command text.
    /// </summary>
    // 実験中
    internal sealed class ProblematicCommandTextDetails
    {
        /// <summary>
        /// Gets information about the command execution associated with the problematic command text.
        /// </summary>
        public CommandExecutionInfo ExecutionInfo { get; }

        /// <summary>
        /// Gets the reason why the command text was detected as problematic.
        /// </summary>
        public ProblematicCommandTextReason Reason { get; }

        internal ProblematicCommandTextDetails(CommandExecutionInfo info, ProblematicCommandTextReason reason)
        {
            ExecutionInfo = info;
            Reason = reason;
        }
    }
}
