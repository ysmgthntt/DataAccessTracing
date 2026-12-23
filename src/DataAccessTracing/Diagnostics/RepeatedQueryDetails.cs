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
        /// Gets the command text with literals replaced by <c>?</c> and <c>IN</c> lists folded, by which the executions were counted.
        /// </summary>
        /// <remarks>
        /// Unlike <see cref="CommandExecutionInfo.CommandText"/>, this usually does not contain literal values, and is the same for every execution of the same shape.
        /// It is the command text as is for commands whose <see cref="System.Data.CommandType"/> is not <see cref="System.Data.CommandType.Text"/>, such as stored procedures,
        /// and for command text with literals whose end depends on the SQL dialect, such as <c>'a\'b'</c>. In those cases, it may contain literal values.
        /// </remarks>
        public string CommandShape { get; }

        /// <summary>
        /// Gets the number of executions of the same query, including this one.
        /// </summary>
        /// <remarks>
        /// This is the count at the time of the notification, not the final total.
        /// Executions are counted when they start, so executions that failed are also included.
        /// </remarks>
        public int ExecutionCount { get; }

        /// <summary>
        /// Gets the number of distinct combinations of values among the counted executions, including this one.
        /// </summary>
        /// <remarks>
        /// Values include input parameter values and literals embedded in the command text.
        /// This value ranges from 1 to <see cref="ExecutionCount"/>: it equals <see cref="ExecutionCount"/> when every execution uses different values,
        /// as in an N+1 query problem, and is 1 when the same values are queried again.
        /// The count is approximate: values are compared in order as formatted strings (binary values by their first 32 bytes and length),
        /// so values split differently across multiple IN lists or named parameters added in a different order may be miscounted.
        /// </remarks>
        public int DistinctValueSetCount { get; }

        /// <summary>
        /// Gets the scope in which the executions were counted.
        /// </summary>
        /// <remarks>
        /// This property is <see langword="null"/> when the executions were counted per connection outside a scope.
        /// </remarks>
        public DataAccessTraceScope? Scope { get; }

        internal RepeatedQueryDetails(CommandExecutionInfo info, string commandShape, int executionCount, int distinctValueSetCount, DataAccessTraceScope? scope)
        {
            ExecutionInfo = info;
            CommandShape = commandShape;
            ExecutionCount = executionCount;
            DistinctValueSetCount = distinctValueSetCount;
            Scope = scope;
        }
    }
}
