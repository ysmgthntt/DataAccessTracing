#if NET
using System;
using System.Data.Common;
using System.Reflection;
using DataAccessTracing.Monitoring;

namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides information about a database batch execution.
    /// </summary>
    public sealed class BatchExecutionInfo
    {
        /// <summary>
        /// Gets the unique identifier of the batch execution.
        /// </summary>
        /// <remarks>
        /// A new identifier is generated each time the batch is executed. It is shared by the
        /// <see cref="CommandExecutionInfo.BatchExecutionId"/> of its command executions.
        /// </remarks>
        public Guid BatchExecutionId { get; }

        /// <summary>
        /// Gets information about the batch.
        /// </summary>
        public CommandInfo CommandInfo { get; }

        /// <summary>
        /// Gets information about the connection used to execute the batch.
        /// </summary>
        /// <remarks>
        /// This property is <see langword="null"/> if the connection is not traced, such as for a batch created directly from a data source.
        /// </remarks>
        public ConnectionInfo? ConnectionInfo { get; }

        /// <summary>
        /// Gets information about the transaction associated with the batch execution.
        /// </summary>
        public TransactionInfo? TransactionInfo { get; }

        /// <summary>
        /// Gets the name of the method used to execute the batch.
        /// </summary>
        public string ExecutionMethodName { get; }

        /// <summary>
        /// Gets the calling method.
        /// </summary>
        /// <remarks>
        /// This property may return <see langword="null" /> if the calling method
        /// cannot be determined, including when called from an asynchronous method,
        /// or if <see cref="DataAccessTracingOptions.IsCallerMethodCaptureEnabled"/> is <see langword="false"/>.
        /// </remarks>
        public MethodBase? CallerMethod { get; }

        /// <summary>
        /// Gets the execution information for each command in the batch, in batch order.
        /// </summary>
        /// <remarks>
        /// The list is empty if the batch contains no commands.
        /// The command execution information shares the batch's execution duration.
        /// </remarks>
        public IReadOnlyList<CommandExecutionInfo> CommandExecutions { get; }

        /// <summary>
        /// Gets the duration of the batch execution.
        /// </summary>
        /// <remarks>
        /// For reader executions, this measures the execution that returns the reader,
        /// not the time spent reading or the reader's lifetime.
        /// </remarks>
        public TimeSpan Duration => _sw.Elapsed;

        /// <summary>
        /// Gets the number of records affected by the batch execution.
        /// </summary>
        /// <remarks>
        /// For a successful <see cref="DbBatch.ExecuteNonQuery"/> or asynchronous non-query execution,
        /// this is the return value. It is 0 for scalar and reader executions.
        /// </remarks>
        public int RecordsAffected { get; internal set; }

        /// <summary>
        /// Gets the exception associated with the batch execution.
        /// </summary>
        /// <remarks>
        /// This property is populated when <see cref="DataAccessTraceHandler.OnBatchException"/>
        /// is invoked and cleared after the execution finishes. It is <see langword="null" />
        /// when execution succeeds.
        /// To use the exception after the notification, such as from another thread, copy it in the handler.
        /// </remarks>
        public Exception? Exception { get; internal set; }

        private readonly TracingContext _context;

        private readonly IStopwatch _sw;

        internal BatchExecutionInfo(Guid batchExecutionId, CommandInfo commandInfo, ConnectionInfo? connectionInfo, TransactionInfo? transactionInfo,
            string executionMethodName, MethodBase? callerMethod, CommandExecutionInfo[] commandExecutions, TracingContext context, IStopwatch sw)
        {
            BatchExecutionId = batchExecutionId;
            CommandInfo = commandInfo;
            ConnectionInfo = connectionInfo;
            TransactionInfo = transactionInfo;
            ExecutionMethodName = executionMethodName;
            CallerMethod = callerMethod;
            CommandExecutions = Array.AsReadOnly(commandExecutions);
            _context = context;
            _sw = sw;
        }

        internal void Begin()
        {
            if (_context.IsParameterValidationEnabled
#if COMMAND_TEXT_VALIDATION
                || _context.IsCommandTextValidationEnabled
#endif
#if UNPARAMETERIZED_QUERY_DETECTION
                || _context.LiteralVariationTracker is not null
#endif
                )
            {
                foreach (var executionInfo in CommandExecutions)
                    executionInfo.Validate();
            }
            _sw.Start();
        }

        internal void End() => _sw.Stop();

        internal void Fail(Exception exception)
        {
            Exception = exception;
            _sw.Stop();
        }

        internal void SetRecordsAffected(DbBatchCommandCollection commands)
        {
            for (int i = 0; i < CommandExecutions.Count; i++)
                CommandExecutions[i].RecordsAffected = commands[i].RecordsAffected;
        }

        private void Dispose()
        {
            Exception = null;
            _sw.Stop();
            foreach (var executionInfo in CommandExecutions)
                executionInfo.Dispose();
        }

        internal struct Disposer(BatchExecutionInfo info) : IDisposable
        {
            public readonly void Dispose() => info.Dispose();
        }

        internal Disposer GetDisposer() => new(this);
    }
}
#endif
