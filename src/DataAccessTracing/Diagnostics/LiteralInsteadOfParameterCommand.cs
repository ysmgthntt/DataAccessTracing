#if LITERAL_INSTEAD_OF_PARAMETER_DETECTION
namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides information about a command shape that was detected embedding values as literals instead of parameters.
    /// </summary>
    // 実験中
    // トレース用のファクトリーやデータソースが生きている間保持するため、リテラルの値や MethodBase は持たない。
    internal sealed class LiteralInsteadOfParameterCommand
    {
        /// <summary>
        /// Gets the command text with literals replaced by <c>?</c> and <c>IN</c> lists folded.
        /// </summary>
        public string CommandShape { get; }

        /// <summary>
        /// Gets the full name of the method that executed the command when it was detected,
        /// or <see langword="null"/> if the caller method was not captured.
        /// </summary>
        public string? CallerMethodName { get; }

        /// <summary>
        /// Gets the date and time when the command was detected.
        /// </summary>
        public DateTimeOffset DetectedAt { get; }

        internal LiteralInsteadOfParameterCommand(string commandShape, string? callerMethodName, DateTimeOffset detectedAt)
        {
            CommandShape = commandShape;
            CallerMethodName = callerMethodName;
            DetectedAt = detectedAt;
        }
    }
}
#endif
