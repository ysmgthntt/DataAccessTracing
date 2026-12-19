namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides details about a query that has been executed repeatedly.
    /// </summary>
    // 実験中
    internal sealed class RepeatedQueryDetails
    {
        /// <summary>
        /// Gets information about the command execution whose count reached the threshold.
        /// </summary>
        public CommandExecutionInfo ExecutionInfo { get; }

        /// <summary>
        /// Gets the number of executions of the same query, including this one.
        /// </summary>
        /// <remarks>
        /// Executions are counted when they start, so executions that failed are also included.
        /// </remarks>
        public int ExecutionCount { get; }

        /// <summary>
        /// Gets the number of distinct combinations of parameter values among the counted executions, including this one.
        /// </summary>
        /// <remarks>
        /// Values include input parameter values and literals embedded in the command text.
        /// This is at most <see cref="ExecutionCount"/>, and 1 when all executions used the same values.
        /// The count is approximate: values are compared in order as formatted strings (binary values by their first 32 bytes and length),
        /// so values split differently across multiple IN lists or named parameters added in a different order may be miscounted.
        /// </remarks>
        public int DistinctParameterSetCount { get; }

        /// <summary>
        /// Gets the scope in which the executions were counted.
        /// </summary>
        /// <remarks>
        /// This property is <see langword="null"/> when the executions were counted per connection outside a scope.
        /// </remarks>
        public DataAccessTraceScope? Scope { get; }

        internal RepeatedQueryDetails(CommandExecutionInfo info, int executionCount, int distinctParameterSetCount, DataAccessTraceScope? scope)
        {
            ExecutionInfo = info;
            ExecutionCount = executionCount;
            DistinctParameterSetCount = distinctParameterSetCount;
            Scope = scope;
        }
    }
}
