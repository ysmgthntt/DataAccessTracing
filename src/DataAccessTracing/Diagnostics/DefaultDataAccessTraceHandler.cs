using System.Diagnostics;

namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides a default implementation of <see cref="DataAccessTraceHandler"/>
    /// that outputs tracing information using <see cref="System.Diagnostics.Trace.WriteLine(string)"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="DataAccessTraceHandler.OnCommandExecuting(CommandExecutionInfo)"/> writes the command text
    /// with parameter values expanded to <see cref="System.Diagnostics.Trace"/>. If this may expose sensitive
    /// or personal information, override that method as needed to customize its handling.
    /// </remarks>
    public class DefaultDataAccessTraceHandler : DataAccessTraceHandler
    {
        /// <inheritdoc />
        protected internal override void OnConnectionOpened(ConnectionInfo info)
        {
            Trace.WriteLine($"Connection Opened Id: {info.ConnectionId}{FormatOpenMethod(info)}");
        }

        /// <inheritdoc />
        protected internal override void OnConnectionClosed(ConnectionInfo info)
        {
            Trace.WriteLine($"Connection Closed Id: {info.ConnectionId}, Duration: {info.Duration}");
        }

        /// <inheritdoc />
        protected internal override void OnBeginTransaction(TransactionInfo info)
        {
            Trace.WriteLine($"Begin Transaction Id: {info.Id}, Connection Id: {info.ConnectionInfo.ConnectionId}");
        }

        /// <inheritdoc />
        protected internal override void OnCommitTransaction(TransactionInfo info)
        {
            Trace.WriteLine($"Commit Transaction Id: {info.Id}, Connection Id: {info.ConnectionInfo.ConnectionId}, Duration: {info.Duration}");
        }

        /// <inheritdoc />
        protected internal override void OnRollbackTransaction(TransactionInfo info)
        {
            Trace.WriteLine($"Rollback Transaction Id: {info.Id}, Connection Id: {info.ConnectionInfo.ConnectionId}, Duration: {info.Duration}");
        }

        /// <inheritdoc />
        protected override void OnCommandExecuting(CommandExecutionInfo info)
        {
            var nl = Environment.NewLine;
            string caller = info.CallerMethod is null ? "" : $"Caller: {GetFullMethodName(info.CallerMethod)}, ";
            Trace.WriteLine($"[{info.ExecutionMethodName}]{nl}{info.GetParameterExpandedCommandText()}{nl}{caller}Execution Id: {info.ExecutionId}{FormatBatchId(info.BatchExecutionId)}");
        }

        /// <inheritdoc />
        protected override void OnCommandExecuted(CommandExecutionInfo info)
        {
            Trace.WriteLine($"Command Executed: {info.ExecutionMethodName}, Duration: {info.Duration}, RecordsAffected: {info.RecordsAffected}, Execution Id: {info.ExecutionId}{FormatBatchId(info.BatchExecutionId)}");
        }

        /// <inheritdoc />
        protected override void OnCommandException(CommandExecutionInfo info)
        {
            // 例外は呼び出し元に伝わるため出力しない。
        }

        /// <inheritdoc />
        protected internal override void OnDataReaderClosed(DataReaderInfo info)
        {
            Trace.WriteLine($"RowCount: {info.RowCount}, Execution Id: {info.ExecutionId}{FormatBatchId(info.BatchExecutionId)}");
        }

        //

        /// <inheritdoc />
        protected internal override void OnUnusedObjectDetected(DbObjectInfo info)
        {
            Trace.WriteLine($"Unused object detected {info.Kind} Id: {info.Id}, Creation Method: {GetFullMethodName(info.CreationMethod)}");
            if (info is CommandInfo { CommandText: not null and not "" } commandInfo)
                Trace.WriteLine($"CommandText: {commandInfo.CommandText}");
        }

        /// <inheritdoc />
        protected override void OnDisposeLeakDetected(DbObjectInfo info)
        {
            Trace.WriteLine($"Dispose leak detected {info.Kind} Id: {info.Id}, Creation Method: {GetFullMethodName(info.CreationMethod)}");
        }

        /// <inheritdoc />
        protected internal override void OnLongOpenConnectionDetected(ConnectionInfo info)
        {
            Trace.WriteLine($"Long open connection detected Id: {info.ConnectionId}, Duration: {info.Duration}{FormatOpenMethod(info)}, Creation Method: {GetFullMethodName(info.CreationMethod)}");
        }

        /// <inheritdoc />
        protected internal override void OnLongRunningTransactionDetected(TransactionInfo info)
        {
            Trace.WriteLine($"Long running transaction detected Id: {info.Id}, Connection Id: {info.ConnectionInfo.ConnectionId}, Duration: {info.Duration}, Creation Method: {GetFullMethodName(info.CreationMethod)}");
        }

        /// <inheritdoc />
        protected internal override void OnTooManyOpenConnectionsDetected(ConnectionInfo info, int openConnectionCount)
        {
            Trace.WriteLine($"Too many open connections detected Count: {openConnectionCount}, Id: {info.ConnectionId}{FormatOpenMethod(info)}, Creation Method: {GetFullMethodName(info.CreationMethod)}");
        }

        /// <inheritdoc />
        protected internal override void OnInvalidParameterDetected(InvalidParameterDetails details)
        {
            Trace.WriteLine($"Invalid parameter detected: {details.Reason}");
            throw new InvalidParameterException(details);
        }

        /// <inheritdoc />
        protected internal override void OnDiagnosticMessage(string message)
        {
            Trace.WriteLine(message);
        }

        //

        private static string FormatOpenMethod(ConnectionInfo info)
            => info.OpenMethod is null ? "" : $", Open Method: {GetFullMethodName(info.OpenMethod)}";

        private static string FormatBatchId(Guid? batchExecutionId)
            => batchExecutionId.HasValue ? $", Batch Id: {batchExecutionId}" : "";
    }
}
