#if NET
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    internal sealed class TracingBatch : DbBatch
    {
        private readonly DbBatch _innerBatch;
        private readonly DataAccessTraceHandler _traceHandler;
        private TracingConnection? _connection;
        private TracingTransaction? _transaction;
        private readonly bool _isParameterValidationEnabled;
        private readonly Func<IStopwatch> _stopwatchFactory;
        private readonly CommandInfo _info;

        internal TracingBatch(DbBatch innerBatch, DataAccessTraceHandler traceHandler, TracingConnection? connection, bool isParameterValidationEnabled)
            : this(innerBatch, traceHandler, connection, isParameterValidationEnabled, SystemStopwatch.Factory)
        { }

        internal TracingBatch(DbBatch innerBatch, DataAccessTraceHandler traceHandler, TracingConnection? connection, bool isParameterValidationEnabled, Func<IStopwatch> stopwatchFactory)
        {
            _innerBatch = innerBatch;
            _traceHandler = traceHandler;
            _connection = connection;
            _isParameterValidationEnabled = isParameterValidationEnabled;
            _stopwatchFactory = stopwatchFactory;
            _info = new(isBatch: true);
        }

        public override int Timeout
        {
            get => _innerBatch.Timeout;
            set => _innerBatch.Timeout = value;
        }

        protected override DbBatchCommandCollection DbBatchCommands => _innerBatch.BatchCommands;

        protected override DbConnection? DbConnection
        {
            get => _connection;
            set
            {
                if (value is TracingConnection tracingConnection)
                {
                    _connection = tracingConnection;
                    _innerBatch.Connection = tracingConnection.InnerConnection;
                }
                else if (value is not null)
                {
                    _connection = new TracingConnection(value, _traceHandler, null, _isParameterValidationEnabled, _stopwatchFactory);
                    _innerBatch.Connection = value;
                }
                else
                {
                    _connection = null;
                    _innerBatch.Connection = null;
                }
            }
        }

        protected override DbTransaction? DbTransaction
        {
            get => _transaction;
            set
            {
                if (value is TracingTransaction tracingTransaction)
                {
                    _transaction = tracingTransaction;
                    _innerBatch.Transaction = tracingTransaction.InnerTransaction;
                }
                else if (value is not null)
                {
                    _transaction = TracingTransaction.Wrap(value, _traceHandler, _connection, _isParameterValidationEnabled, _stopwatchFactory);
                    _innerBatch.Transaction = value;
                }
                else
                {
                    _transaction = null;
                    _innerBatch.Transaction = null;
                }
            }
        }

        protected override DbBatchCommand CreateDbBatchCommand() => _innerBatch.CreateBatchCommand();

        public override void Cancel() => _innerBatch.Cancel();

        public override void Prepare() => _innerBatch.Prepare();

        public override Task PrepareAsync(CancellationToken cancellationToken = default) => _innerBatch.PrepareAsync(cancellationToken);

        public override int ExecuteNonQuery()
        {
            using var _ = BeginExecution(out var info);
            int recordsAffected;
            try
            {
                recordsAffected = _innerBatch.ExecuteNonQuery();
                info.RecordsAffected = recordsAffected;
                info.SetRecordsAffected(_innerBatch.BatchCommands);
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.OnBatchException(info);
                throw;
            }
            info.End();
            _traceHandler.OnBatchExecuted(info);
            return recordsAffected;
        }

        public override object? ExecuteScalar()
        {
            using var _ = BeginExecution(out var info);
            object? result;
            try
            {
                result = _innerBatch.ExecuteScalar();
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.OnBatchException(info);
                throw;
            }
            info.End();
            _traceHandler.OnBatchExecuted(info);
            return result;
        }

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            using var _ = BeginExecution(out var info);
            DbDataReader innerReader;
            try
            {
                innerReader = _innerBatch.ExecuteReader(behavior);
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.OnBatchException(info);
                throw;
            }
            info.End();
            _traceHandler.OnBatchExecuted(info);
            return new TracingDataReader(innerReader, _traceHandler, GetReaderExecutionId(info.CommandExecutions), info.BatchExecutionId, _stopwatchFactory(), behavior, _connection);
        }

        public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken = default)
        {
            using var _ = BeginExecution(out var info);
            int recordsAffected;
            try
            {
                recordsAffected = await _innerBatch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                info.RecordsAffected = recordsAffected;
                info.SetRecordsAffected(_innerBatch.BatchCommands);
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.OnBatchException(info);
                throw;
            }
            info.End();
            _traceHandler.OnBatchExecuted(info);
            return recordsAffected;
        }

        public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken = default)
        {
            using var _ = BeginExecution(out var info);
            object? result;
            try
            {
                result = await _innerBatch.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.OnBatchException(info);
                throw;
            }
            info.End();
            _traceHandler.OnBatchExecuted(info);
            return result;
        }

        protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken)
        {
            using var _ = BeginExecution(out var info);
            DbDataReader innerReader;
            try
            {
                innerReader = await _innerBatch.ExecuteReaderAsync(behavior, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.OnBatchException(info);
                throw;
            }
            info.End();
            _traceHandler.OnBatchExecuted(info);
            return new TracingDataReader(innerReader, _traceHandler, GetReaderExecutionId(info.CommandExecutions), info.BatchExecutionId, _stopwatchFactory(), behavior, _connection);
        }

        [SuppressMessage("Usage", "CA2215")]
        public override void Dispose()
        {
            if (!_info.IsUsed)
                _info.CommandText = GetCommandText();

            _innerBatch.Dispose();

            // dispose check
            GC.SuppressFinalize(this);
            if (!_info.IsUsed)
                _traceHandler.OnUnusedObjectDetected(_info);
        }

        [SuppressMessage("Usage", "CA2215")]
        public override async ValueTask DisposeAsync()
        {
            if (!_info.IsUsed)
                _info.CommandText = GetCommandText();

            await _innerBatch.DisposeAsync().ConfigureAwait(false);

            // dispose check
            GC.SuppressFinalize(this);
            if (!_info.IsUsed)
                _traceHandler.OnUnusedObjectDetected(_info);
        }

        //

        private string GetCommandText()
            => string.Join(";" + Environment.NewLine, _innerBatch.BatchCommands.Select(c => c.CommandText));

        internal void Used()
        {
            _info.Used();
            _connection?.Info.Used();
            _transaction?.Info.Used();
        }

        private BatchExecutionInfo.Disposer BeginExecution(out BatchExecutionInfo info, [CallerMemberName] string methodName = "")
        {
            Used();
            var callerMethod = DataAccessTrace.GetCallerMethod(3);
            var stopwatch = _stopwatchFactory();
            var connectionInfo = _connection?.Info;
            var transactionInfo = _transaction?.Info;
            var batchExecutionId = Guid.NewGuid();
            var commands = _innerBatch.BatchCommands;
            var commandExecutions = new CommandExecutionInfo[commands.Count];
            for (int i = 0; i < commandExecutions.Length; i++)
            {
                var command = commands[i];
                commandExecutions[i] = new CommandExecutionInfo(_info, connectionInfo, transactionInfo, command.CommandText, command.CommandType, command.Parameters,
                    methodName, callerMethod, _traceHandler, _isParameterValidationEnabled, stopwatch, batchExecutionId);
            }
            info = new BatchExecutionInfo(batchExecutionId, _info, connectionInfo, transactionInfo, methodName, callerMethod, commandExecutions, stopwatch);
            var disposer = info.GetDisposer();
            try
            {
                _traceHandler.OnBatchExecuting(info);
                info.Begin(_isParameterValidationEnabled);
            }
            catch
            {
                disposer.Dispose();
                throw;
            }
            return disposer;
        }

        // リーダーはバッチ全体で一つのため、先頭のコマンドの ExecutionId を使用する。
        private static Guid GetReaderExecutionId(IReadOnlyList<CommandExecutionInfo> commandExecutions)
            => commandExecutions.Count > 0 ? commandExecutions[0].ExecutionId : Guid.NewGuid();

        // dispose check
        ~TracingBatch()
        {
            try
            {
                _traceHandler.OnDisposeLeakDetected(_info);
            }
            catch { }
        }
    }
}
#endif
