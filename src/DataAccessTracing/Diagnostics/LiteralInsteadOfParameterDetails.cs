namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides details about a command that embeds values as literals instead of parameters.
    /// </summary>
    // 実験中
    // 以前の実行のリテラルの値は機密情報を含むことがあるため、持たない。
    internal sealed class LiteralInsteadOfParameterDetails
    {
        /// <summary>
        /// Gets information about the command execution whose literal values differ from the first execution of the same shape.
        /// </summary>
        public CommandExecutionInfo ExecutionInfo { get; }

        internal LiteralInsteadOfParameterDetails(CommandExecutionInfo info)
        {
            ExecutionInfo = info;
        }
    }
}
