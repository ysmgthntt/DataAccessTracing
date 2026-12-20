namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides details about a command that embeds values as literals instead of parameters.
    /// </summary>
    // 実験中
    // 以前の実行のリテラルの値は機密情報を含むことがあるため、持たない。
    internal sealed class UnparameterizedQueryDetails
    {
        /// <summary>
        /// Gets information about the command execution whose literal values differ from the first execution of the same shape.
        /// </summary>
        public CommandExecutionInfo ExecutionInfo { get; }

        /// <summary>
        /// Gets the command text with literals replaced by <c>?</c> and <c>IN</c> lists folded.
        /// </summary>
        /// <remarks>
        /// Unlike <see cref="CommandExecutionInfo.CommandText"/>, this usually does not contain literal values, and is the same for every execution of the same shape.
        /// It may contain literal values in comments or in syntax that is not recognized as a literal.
        /// </remarks>
        public string CommandShape { get; }

        internal UnparameterizedQueryDetails(CommandExecutionInfo info, string commandShape)
        {
            ExecutionInfo = info;
            CommandShape = commandShape;
        }
    }
}
