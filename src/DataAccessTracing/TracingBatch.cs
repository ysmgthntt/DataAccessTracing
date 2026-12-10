#if NET
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Internal;
using DataAccessTracing.Monitoring;

namespace DataAccessTracing
{
    internal sealed class TracingBatch : DbBatch
    {
        private readonly DbBatch _innerBatch;
        private readonly DataAccessTraceHandler _traceHandler;
        private TracingConnection? _connection;
        private TracingTransaction? _transaction;
        private readonly TracingContext _context;
        private readonly CommandInfo _info;

        internal TracingBatch(DbBatch innerBatch, TracingContext context, TracingConnection? connection)
        {
            _innerBatch = innerBatch;
            _traceHandler = context.TraceHandler;
            _connection = connection;
            _context = context;
            _info = new(context, isBatch: true);
        }

        // for Test
        internal TracingBatch(DbBatch innerBatch, DataAccessTraceHandler traceHandler, TracingConnection? connection = null, Func<IStopwatch>? stopwatchFactory = null)
            : this(innerBatch, new TracingContext(traceHandler, stopwatchFactory: stopwatchFactory), connection)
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
                    DbConnection connection => TracingConnection.Wrap(connection, _context),
                    null => null,
                };
                _innerBatch.Connection = tracingConnection?.InnerConnection;
                _connection = tracingConnection;
            }
        }

        protected override DbTransaction? DbTransaction
        {
            // プロバイダーによっては完了したトランザクションを null に戻すため、内部のバッチに合わせる。
            get => _innerBatch.Transaction is null ? null : _transaction;
            set
            {
                var tracingTransaction = value switch
                {
                    TracingTransaction transaction => transaction,
                    DbTransaction transaction => TracingTransaction.Wrap(transaction, _context, _connection),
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
                _traceHandler.NotifyBatchException(info, ex);
                throw;
            }
            _traceHandler.NotifyBatchExecuted(info);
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
                _traceHandler.NotifyBatchException(info, ex);
                throw;
            }
            _traceHandler.NotifyBatchExecuted(info);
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
                _traceHandler.NotifyBatchException(info, ex);
                throw;
            }
            NotifyReaderExecuted(info, innerReader, behavior, connection);
            return new TracingDataReader(innerReader, _context, info.CallerMethod, GetReaderExecutionId(info.CommandExecutions), info.BatchExecutionId, behavior, connection);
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
                _traceHandler.NotifyBatchException(info, ex);
                throw;
            }
            _traceHandler.NotifyBatchExecuted(info);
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
                _traceHandler.NotifyBatchException(info, ex);
                throw;
            }
            _traceHandler.NotifyBatchExecuted(info);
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
                _traceHandler.NotifyBatchException(info, ex);
                throw;
            }
            NotifyReaderExecuted(info, innerReader, behavior, connection);
            // 内部のバッチの処理が中断すると、再開後のスタックには呼び出し元のフレームがないため、await の前に取得した呼び出し元を使う。
            return new TracingDataReader(innerReader, _context, info.CallerMethod, GetReaderExecutionId(info.CommandExecutions), info.BatchExecutionId, behavior, connection);
        }

        [SuppressMessage("Usage", "CA2215")]
        public override void Dispose()
        {
            bool unused = PrepareUnusedNotification();
            _innerBatch.Dispose();
            CompleteDispose(unused);
        }

        [SuppressMessage("Usage", "CA2215")]
        public override async ValueTask DisposeAsync()
        {
            bool unused = PrepareUnusedNotification();
            await _innerBatch.DisposeAsync().ConfigureAwait(false);
            CompleteDispose(unused);
        }

        private bool PrepareUnusedNotification()
        {
            // 未使用なら、通知用に Dispose 前の CommandText を保存して true を返す。
            // TracingCommand と異なりパラメーターは見ない。データの状態によって使うコマンドを分岐する使い方は、バッチでは想定しないため。
            if (_info.IsUsed)
                return false;
            _info.CommandText = GetCommandText();
            return true;
        }

        // Dispose / DisposeAsync の最後に、ファイナライザーを抑止し、未使用なら通知する。
        private void CompleteDispose(bool unused)
        {
            // dispose check
            GC.SuppressFinalize(this);
            if (unused)
                _traceHandler.OnUnusedObjectDetected(_info);
        }

        //

        private string GetCommandText()
            => string.Join(";" + Environment.NewLine, _innerBatch.BatchCommands.Select(c => c.CommandText));

        // 実行に使われるトランザクション。完了したトランザクションは、プロバイダーによっては Transaction に残るが、実行には使われない。
        // 接続の Close で暗黙にロールバックされたものも除く。生のトランザクションを利用者が直接 Commit した場合は、
        // 内部のバッチが null に戻さない限り、完了を判別できない。
        private TracingTransaction? ActiveTransaction
            => _transaction is { IsCompleted: false, Info.IsConnectionOpenSinceBegin: true } && _innerBatch.Transaction is not null ? _transaction : null;

        internal void Used()
        {
            _info.Used();
            _connection?.Info.Used();
            ActiveTransaction?.Info.Used();
        }

        private BatchExecutionInfo.Disposer BeginExecution(out BatchExecutionInfo info, [CallerMemberName] string methodName = "")
        {
            Used();
            var callerMethod = CallerMethodResolver.GetCallerMethod(2 /* 3 */, _context);
            var stopwatch = _context.StopwatchFactory();
            var connectionInfo = _connection?.Info;
            var transactionInfo = ActiveTransaction?.Info;
            var batchExecutionId = Guid.NewGuid();
            var commands = _innerBatch.BatchCommands;
            var commandExecutions = new CommandExecutionInfo[commands.Count];
            for (int i = 0; i < commandExecutions.Length; i++)
            {
                var command = commands[i];
                commandExecutions[i] = new CommandExecutionInfo(_info, connectionInfo, transactionInfo, command.CommandText, command.CommandType, command.Parameters,
                    methodName, callerMethod, _context, stopwatch, batchExecutionId);
            }
            info = new BatchExecutionInfo(batchExecutionId, _info, connectionInfo, transactionInfo, methodName, callerMethod, commandExecutions, _context, stopwatch);
            var disposer = info.GetDisposer();
            try
            {
                _traceHandler.NotifyBatchExecuting(info);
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
                _traceHandler.NotifyBatchExecuted(info);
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
        ~TracingBatch() => DataAccessTraceHandler.NotifyDisposeLeak(_traceHandler, _info);
    }
}
#endif
