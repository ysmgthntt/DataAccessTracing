using System.Text;
using DataAccessTracing.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ILoggerSample
{
    /// <summary>
    /// A sample <see cref="DataAccessTraceHandler"/> that writes tracing events to an <see cref="ILogger"/>
    /// as structured log entries under the <see cref="CategoryName"/> category.
    /// </summary>
    public sealed partial class LoggerTraceHandler : DataAccessTraceHandler
    {
        /// <summary>
        /// The log category name, used to configure the log level (e.g. "Logging:LogLevel:DataAccessTracing").
        /// </summary>
        public const string CategoryName = "DataAccessTracing";

        private readonly ILogger _logger;

        public LoggerTraceHandler(ILoggerFactory loggerFactory)
        {
            ArgumentNullException.ThrowIfNull(loggerFactory);
            _logger = loggerFactory.CreateLogger(CategoryName);
        }

        /// <summary>
        /// Gets or sets whether parameter values are expanded in logged command text.
        /// Set to <see langword="false"/> to log only the raw command text without parameter values.
        /// </summary>
        public bool ExpandCommandParameters { get; set; } = true;

        /// <summary>
        /// Gets or sets whether the exception and formatted command text are logged when a command or batch fails.
        /// </summary>
        /// <remarks>
        /// Disabled by default, like <see cref="DefaultDataAccessTraceHandler"/>,
        /// because the exception propagates to the caller and is usually logged there, which would log it twice.
        /// </remarks>
        public bool TraceCommandExceptions { get; set; }

        /// <summary>
        /// Gets or sets whether an <see cref="InvalidParameterException"/> is thrown when invalid parameters are detected.
        /// </summary>
        public bool ThrowOnValidationFailure { get; set; } = true;

        // The generated Log* methods check IsEnabled themselves.
        // An explicit IsEnabled check is needed only to skip costly argument preparation,
        // such as parameter expansion or formatting method names into strings.

        protected override void OnConnectionOpened(ConnectionInfo info)
        {
            if (!_logger.IsEnabled(LogLevel.Debug))
                return;

            LogConnectionOpened(info.ConnectionId, GetFullMethodName(info.OpenMethod));
        }

        protected override void OnConnectionClosed(ConnectionInfo info)
        {
            LogConnectionClosed(info.ConnectionId, info.Duration);
        }

        protected override void OnBeginTransaction(TransactionInfo info)
        {
            LogBeginTransaction(info.Id, info.ConnectionInfo.ConnectionId);
        }

        protected override void OnCommitTransaction(TransactionInfo info)
        {
            LogCommitTransaction(info.Id, info.ConnectionInfo.ConnectionId, info.Duration);
        }

        protected override void OnRollbackTransaction(TransactionInfo info)
        {
            LogRollbackTransaction(info.Id, info.ConnectionInfo.ConnectionId, info.Duration);
        }

        protected override void OnCommandExecuting(CommandExecutionInfo info)
        {
            if (!_logger.IsEnabled(LogLevel.Debug))
                return;

            string commandText = ExpandCommandParameters
                ? info.GetParameterExpandedCommandText()
                : info.CommandText;
            LogCommandExecuting(info.ExecutionMethodName, info.ExecutionId, info.BatchExecutionId, GetFullMethodName(info.CallerMethod), commandText);
        }

        protected override void OnCommandExecuted(CommandExecutionInfo info)
        {
            LogCommandExecuted(info.ExecutionMethodName, info.Duration, info.RecordsAffected, info.ExecutionId, info.BatchExecutionId);
        }

        protected override void OnCommandException(CommandExecutionInfo info)
        {
            if (!TraceCommandExceptions || info.IsInBatch || !_logger.IsEnabled(LogLevel.Error))
                return;

            string commandText = ExpandCommandParameters
                ? info.GetFormattedExpandedCommandText()
                : info.CommandText;
            LogCommandException(info.Exception, info.ExecutionMethodName, info.ExecutionId, commandText);
        }

        protected override void OnBatchException(BatchExecutionInfo info)
        {
            if (!TraceCommandExceptions || !_logger.IsEnabled(LogLevel.Error))
                return;

            var sb = new StringBuilder();
            foreach (var executionInfo in info.CommandExecutions)
            {
                if (sb.Length > 0)
                    sb.AppendLine();
                string commandText = ExpandCommandParameters
                    ? executionInfo.GetFormattedExpandedCommandText()
                    : executionInfo.CommandText;
                sb.Append(commandText)
                  .Append(" (ExecutionId: ")
                  .Append(executionInfo.ExecutionId)
                  .Append(')');
            }

            LogBatchException(info.Exception, info.ExecutionMethodName, info.BatchExecutionId, sb.ToString());
        }

        protected override void OnDataReaderClosed(DataReaderInfo info)
        {
            LogDataReaderClosed(info.RowCount, info.ExecutionId, info.BatchExecutionId);
        }

        protected override void OnUnusedObjectDetected(DbObjectInfo info)
        {
            if (!_logger.IsEnabled(LogLevel.Warning))
                return;

            string? commandText = info is CommandInfo { CommandText: not null and not "" } commandInfo
                ? commandInfo.CommandText
                : null;
            LogUnusedObjectDetected(info.Kind, info.Id, GetFullMethodName(info.CreationMethod), commandText);
        }

        protected override void OnDisposeLeakDetected(DbObjectInfo info)
        {
            if (!_logger.IsEnabled(LogLevel.Warning))
                return;

            LogDisposeLeakDetected(info.Kind, info.Id, GetFullMethodName(info.CreationMethod));
        }

        protected override void OnLongOpenConnectionDetected(ConnectionInfo info)
        {
            if (!_logger.IsEnabled(LogLevel.Warning))
                return;

            LogLongOpenConnectionDetected(info.ConnectionId, info.Duration, GetFullMethodName(info.OpenMethod), GetFullMethodName(info.CreationMethod));
        }

        protected override void OnLongRunningTransactionDetected(TransactionInfo info)
        {
            if (!_logger.IsEnabled(LogLevel.Warning))
                return;

            LogLongRunningTransactionDetected(info.Id, info.ConnectionInfo.ConnectionId, info.Duration, GetFullMethodName(info.CreationMethod));
        }

        // Logged at Debug, not Warning, because relying on dispose to roll back is a common pattern.
        // DefaultDataAccessTraceHandler does not report this at all for the same reason.
        protected override void OnUncompletedTransactionDetected(TransactionInfo info)
        {
            if (!_logger.IsEnabled(LogLevel.Debug))
                return;

            LogUncompletedTransactionDetected(info.Id, info.ConnectionInfo.ConnectionId, info.Duration, GetFullMethodName(info.CreationMethod));
        }

        protected override void OnTooManyOpenConnectionsDetected(ConnectionInfo info, int openConnectionCount)
        {
            if (!_logger.IsEnabled(LogLevel.Warning))
                return;

            LogTooManyOpenConnectionsDetected(openConnectionCount, info.ConnectionId, GetFullMethodName(info.OpenMethod), GetFullMethodName(info.CreationMethod));
        }

        protected override void OnInvalidParameterDetected(InvalidParameterDetails details)
        {
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                var info = details.ExecutionInfo;
                string parameterNames = string.Join(", ", details.InvalidParameters.Select(p => string.IsNullOrEmpty(p.ParameterName) ? "(unnamed)" : p.ParameterName));
                LogInvalidParameterDetected(details.Reason, parameterNames, info.CommandTextHash, info.ExecutionId, info.BatchExecutionId);
            }

            if (ThrowOnValidationFailure)
                throw new InvalidParameterException(details);
        }

        // Diagnostic messages are reported by DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders
        // to the default handler only, so this is called only when this handler is also set
        // to DataAccessTrace.DefaultOptions.TraceHandler. Not called in this sample, which uses a factory from DI.
        // Logged at Information because most messages, such as "Already replaced", are not problems.
        protected override void OnDiagnosticMessage(string message)
        {
            LogDiagnosticMessage(message);
        }

        // ---- LoggerMessage definitions ----
        // Each placeholder becomes a named property of the log entry, so values such as ConnectionId or Duration
        // can be searched and aggregated by structured log stores. EventId identifies the kind of event.

        [LoggerMessage(EventId = 1001, Level = LogLevel.Debug, Message = "Connection opened. ConnectionId: {ConnectionId}, OpenMethod: {OpenMethod}")]
        private partial void LogConnectionOpened(Guid connectionId, string openMethod);

        [LoggerMessage(EventId = 1002, Level = LogLevel.Debug, Message = "Connection closed. ConnectionId: {ConnectionId}, Duration: {Duration}")]
        private partial void LogConnectionClosed(Guid connectionId, TimeSpan duration);

        [LoggerMessage(EventId = 1003, Level = LogLevel.Debug, Message = "Transaction begun. TransactionId: {TransactionId}, ConnectionId: {ConnectionId}")]
        private partial void LogBeginTransaction(Guid transactionId, Guid connectionId);

        [LoggerMessage(EventId = 1004, Level = LogLevel.Debug, Message = "Transaction committed. TransactionId: {TransactionId}, ConnectionId: {ConnectionId}, Duration: {Duration}")]
        private partial void LogCommitTransaction(Guid transactionId, Guid connectionId, TimeSpan duration);

        [LoggerMessage(EventId = 1005, Level = LogLevel.Debug, Message = "Transaction rolled back. TransactionId: {TransactionId}, ConnectionId: {ConnectionId}, Duration: {Duration}")]
        private partial void LogRollbackTransaction(Guid transactionId, Guid connectionId, TimeSpan duration);

        [LoggerMessage(EventId = 1006, Level = LogLevel.Debug, Message = "Command executing ({ExecutionMethodName}). ExecutionId: {ExecutionId}, BatchId: {BatchExecutionId}, Caller: {CallerMethod}, CommandText: {CommandText}")]
        private partial void LogCommandExecuting(string executionMethodName, Guid executionId, Guid? batchExecutionId, string callerMethod, string commandText);

        [LoggerMessage(EventId = 1007, Level = LogLevel.Debug, Message = "Command executed ({ExecutionMethodName}). Duration: {Duration}, RecordsAffected: {RecordsAffected}, ExecutionId: {ExecutionId}, BatchId: {BatchExecutionId}")]
        private partial void LogCommandExecuted(string executionMethodName, TimeSpan duration, int recordsAffected, Guid executionId, Guid? batchExecutionId);

        [LoggerMessage(EventId = 1008, Level = LogLevel.Error, Message = "Command failed ({ExecutionMethodName}). ExecutionId: {ExecutionId}, CommandText: {CommandText}")]
        private partial void LogCommandException(Exception? exception, string executionMethodName, Guid executionId, string commandText);

        [LoggerMessage(EventId = 1009, Level = LogLevel.Error, Message = "Batch failed ({ExecutionMethodName}). BatchId: {BatchExecutionId}, Commands: {Commands}")]
        private partial void LogBatchException(Exception? exception, string executionMethodName, Guid batchExecutionId, string commands);

        [LoggerMessage(EventId = 1010, Level = LogLevel.Debug, Message = "DataReader closed. RowCount: {RowCount}, ExecutionId: {ExecutionId}, BatchId: {BatchExecutionId}")]
        private partial void LogDataReaderClosed(int rowCount, Guid executionId, Guid? batchExecutionId);

        [LoggerMessage(EventId = 2001, Level = LogLevel.Warning, Message = "Unused object detected. Kind: {ObjectKind}, Id: {ObjectId}, CreationMethod: {CreationMethod}, CommandText: {CommandText}")]
        private partial void LogUnusedObjectDetected(DbObjectKind objectKind, Guid objectId, string creationMethod, string? commandText);

        [LoggerMessage(EventId = 2002, Level = LogLevel.Warning, Message = "Dispose leak detected. Kind: {ObjectKind}, Id: {ObjectId}, CreationMethod: {CreationMethod}")]
        private partial void LogDisposeLeakDetected(DbObjectKind objectKind, Guid objectId, string creationMethod);

        [LoggerMessage(EventId = 2003, Level = LogLevel.Warning, Message = "Long open connection detected. ConnectionId: {ConnectionId}, Duration: {Duration}, OpenMethod: {OpenMethod}, CreationMethod: {CreationMethod}")]
        private partial void LogLongOpenConnectionDetected(Guid connectionId, TimeSpan duration, string openMethod, string creationMethod);

        [LoggerMessage(EventId = 2004, Level = LogLevel.Warning, Message = "Long running transaction detected. TransactionId: {TransactionId}, ConnectionId: {ConnectionId}, Duration: {Duration}, CreationMethod: {CreationMethod}")]
        private partial void LogLongRunningTransactionDetected(Guid transactionId, Guid connectionId, TimeSpan duration, string creationMethod);

        [LoggerMessage(EventId = 2005, Level = LogLevel.Debug, Message = "Uncompleted transaction detected. TransactionId: {TransactionId}, ConnectionId: {ConnectionId}, Duration: {Duration}, CreationMethod: {CreationMethod}")]
        private partial void LogUncompletedTransactionDetected(Guid transactionId, Guid connectionId, TimeSpan duration, string creationMethod);

        [LoggerMessage(EventId = 2006, Level = LogLevel.Warning, Message = "Too many open connections detected. Count: {OpenConnectionCount}, ConnectionId: {ConnectionId}, OpenMethod: {OpenMethod}, CreationMethod: {CreationMethod}")]
        private partial void LogTooManyOpenConnectionsDetected(int openConnectionCount, Guid connectionId, string openMethod, string creationMethod);

        [LoggerMessage(EventId = 2007, Level = LogLevel.Warning, Message = "Invalid parameter detected. Reason: {Reason}, Parameters: {ParameterNames}, CommandTextHash: {CommandTextHash}, ExecutionId: {ExecutionId}, BatchId: {BatchExecutionId}")]
        private partial void LogInvalidParameterDetected(InvalidParameterReason reason, string parameterNames, string commandTextHash, Guid executionId, Guid? batchExecutionId);

        [LoggerMessage(EventId = 2008, Level = LogLevel.Information, Message = "{DiagnosticMessage}")]
        private partial void LogDiagnosticMessage(string diagnosticMessage);
    }
}
