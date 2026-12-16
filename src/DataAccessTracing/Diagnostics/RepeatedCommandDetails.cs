namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides details about a query that has been executed repeatedly.
    /// </summary>
    // 実験中
    internal sealed class RepeatedCommandDetails
    {
        /// <summary>
        /// Gets information about the command execution whose count reached the threshold.
        /// </summary>
        public CommandExecutionInfo ExecutionInfo { get; }

        /// <summary>
        /// Gets the number of executions of the same query, including this one.
        /// </summary>
        public int ExecutionCount { get; }

        /// <summary>
        /// Gets the number of distinct combinations of parameter values among the counted executions, including this one.
        /// </summary>
        /// <remarks>
        /// Values include input parameter values and literals embedded in the command text.
        /// This is equal to <see cref="ExecutionCount"/> when every execution used different values, and 1 when all used the same values.
        /// </remarks>
        public int DistinctParameterCount { get; }

        /// <summary>
        /// Gets the scope in which the executions were counted.
        /// </summary>
        /// <remarks>
        /// This property is <see langword="null"/> when the executions were counted per connection outside a scope.
        /// </remarks>
        public DataAccessTraceScope? Scope { get; }

        internal RepeatedCommandDetails(CommandExecutionInfo info, int executionCount, int distinctParameterCount, DataAccessTraceScope? scope)
        {
            ExecutionInfo = info;
            ExecutionCount = executionCount;
            DistinctParameterCount = distinctParameterCount;
            Scope = scope;
        }
    }
}
