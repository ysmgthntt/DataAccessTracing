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
        private readonly TracingContext _context;
        private readonly Func<IStopwatch> _stopwatchFactory;
        private readonly CommandInfo _info;

        internal TracingBatch(DbBatch innerBatch, TracingContext context, TracingConnection? connection)
            : this(innerBatch, context, connection, SystemStopwatch.Factory)
        { }

        internal TracingBatch(DbBatch innerBatch, TracingContext context, TracingConnection? connection, Func<IStopwatch> stopwatchFactory)
        {
            _innerBatch = innerBatch;
            _traceHandler = context.TraceHandler;
            _connection = connection;
            _context = context;
            _stopwatchFactory = stopwatchFactory;
            _info = new(context, isBatch: true);
        }

        // for Test
        internal TracingBatch(DbBatch innerBatch, DataAccessTraceHandler traceHandler, TracingConnection? connection = null, Func<IStopwatch>? stopwatchFactory = null)
            : this(innerBatch, new TracingContext(traceHandler, false), connection, stopwatchFactory ?? SystemStopwatch.Factory)
        { }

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
                var tracingConnection = value switch
                {
                    TracingConnection connection => connection,
                    DbConnection connection => TracingConnection.Wrap(connection, _context, _stopwatchFactory),
                    null => null,
                };
                _innerBatch.Connection = tracingConnection?.InnerConnection;
                _connection = tracingConnection;
            }
        }

        protected override DbTransaction? DbTransaction
        {
            get => _transaction;
            set
            {
                var tracingTransaction = value switch
                {
                    TracingTransaction transaction => transaction,
                    DbTransaction transaction => TracingTransaction.Wrap(transaction, _context, _connection, _stopwatchFactory),
                    null => null,
                };
                _innerBatch.Transaction = tracingTransaction?.InnerTransaction;
                _transaction = tracingTransaction;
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
                _traceHandler.NotifyBatchException(info);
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
                _traceHandler.NotifyBatchException(info);
                throw;
            }
            info.End();
            _traceHandler.OnBatchExecuted(info);
            return result;
        }

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            using var _ = BeginExecution(out var info);
            var connection = _connection;
            DbDataReader innerReader;
            try
            {
                innerReader = _innerBatch.ExecuteReader(behavior);
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.NotifyBatchException(info);
                throw;
            }
            info.End();
            NotifyReaderExecuted(info, innerReader, behavior, connection);
            return new TracingDataReader(innerReader, _context, GetReaderExecutionId(info.CommandExecutions), info.BatchExecutionId, _stopwatchFactory(), behavior, connection);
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
                _traceHandler.NotifyBatchException(info);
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
                _traceHandler.NotifyBatchException(info);
                throw;
            }
            info.End();
            _traceHandler.OnBatchExecuted(info);
            return result;
        }

        protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken)
        {
            using var _ = BeginExecution(out var info);
            var connection = _connection;
            DbDataReader innerReader;
            try
            {
                innerReader = await _innerBatch.ExecuteReaderAsync(behavior, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.NotifyBatchException(info);
                throw;
            }
            info.End();
            NotifyReaderExecuted(info, innerReader, behavior, connection);
            return new TracingDataReader(innerReader, _context, GetReaderExecutionId(info.CommandExecutions), info.BatchExecutionId, _stopwatchFactory(), behavior, connection);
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
            var callerMethod = DataAccessTrace.GetCallerMethod(2 /* 3 */, _context);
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
                    methodName, callerMethod, _context, stopwatch, batchExecutionId);
            }
            info = new BatchExecutionInfo(batchExecutionId, _info, connectionInfo, transactionInfo, methodName, callerMethod, commandExecutions, stopwatch);
            var disposer = info.GetDisposer();
            try
            {
                _traceHandler.OnBatchExecuting(info);
                info.Begin(_context.IsParameterValidationEnabled);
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

        // ハンドラーで例外が発生した場合、呼び出し元に DataReader が返らず破棄できなくなるため、ここで破棄する。
        // 破棄時の例外は無視し、きっかけとなったハンドラーの例外を伝える。
        private void NotifyReaderExecuted(BatchExecutionInfo info, DbDataReader innerReader, CommandBehavior behavior, TracingConnection? connection)
        {
            try
            {
                _traceHandler.OnBatchExecuted(info);
            }
            catch
            {
                try
                {
                    innerReader.Dispose();
                    TracingDataReader.SuppressConnectionFinalizer(connection, behavior);
                }
                catch { }
                throw;
            }
        }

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
