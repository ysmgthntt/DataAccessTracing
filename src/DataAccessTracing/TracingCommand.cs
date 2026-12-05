using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    internal sealed class TracingCommand : DbCommand
    {
        private readonly DbCommand _innerCommand;
        private readonly DataAccessTraceHandler _traceHandler;
        private TracingConnection? _connection;
        private TracingTransaction? _transaction;
        private readonly TracingContext _context;
        private readonly Func<IStopwatch> _stopwatchFactory;
        private readonly CommandInfo _info;

        internal TracingCommand(DbCommand innerCommand, TracingContext context, TracingConnection? connection)
            : this(innerCommand, context, connection, SystemStopwatch.Factory)
        { }

        internal TracingCommand(DbCommand innerCommand, TracingContext context, TracingConnection? connection, Func<IStopwatch> stopwatchFactory)
        {
            _innerCommand = innerCommand;
            _traceHandler = context.TraceHandler;
            _connection = connection;
            _context = context;
            _stopwatchFactory = stopwatchFactory;
            _info = new(context);
        }

        // for Test
        internal TracingCommand(DbCommand innerCommand, DataAccessTraceHandler traceHandler, TracingConnection? connection = null, Func<IStopwatch>? stopwatchFactory = null)
            : this(innerCommand, new TracingContext(traceHandler, false), connection, stopwatchFactory ?? SystemStopwatch.Factory)
        { }

        //

#if NET
        [AllowNull]
#endif
        public override string CommandText
        {
            get => _innerCommand.CommandText;
            set => _innerCommand.CommandText = value;
        }

        public override int CommandTimeout
        {
            get => _innerCommand.CommandTimeout;
            set => _innerCommand.CommandTimeout = value;
        }

        public override CommandType CommandType
        {
            get => _innerCommand.CommandType;
            set => _innerCommand.CommandType = value;
        }

        public override bool DesignTimeVisible
        {
            get => _innerCommand.DesignTimeVisible;
            set => _innerCommand.DesignTimeVisible = value;
        }

        public override ISite? Site
        {
            get => _innerCommand.Site;
            set => _innerCommand.Site = value;
        }

        public override UpdateRowSource UpdatedRowSource
        {
            get => _innerCommand.UpdatedRowSource;
            set => _innerCommand.UpdatedRowSource = value;
        }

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
                _innerCommand.Connection = tracingConnection?.InnerConnection;
                _connection = tracingConnection;
            }
        }

        protected override DbParameterCollection DbParameterCollection => _innerCommand.Parameters;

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
                _innerCommand.Transaction = tracingTransaction?.InnerTransaction;
                _transaction = tracingTransaction;
            }
        }

        public override void Cancel() => _innerCommand.Cancel();

        public override void Prepare() => _innerCommand.Prepare();

        protected override DbParameter CreateDbParameter() => _innerCommand.CreateParameter();

        public override int ExecuteNonQuery()
        {
            using var _ = BeginExecution(out var info);
            int recordsAffected;
            try
            {
                recordsAffected = _innerCommand.ExecuteNonQuery();
                info.RecordsAffected = recordsAffected;
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.NotifyCommandException(info);
                throw;
            }
            info.End();
            _traceHandler.OnCommandExecuted(info);
            return recordsAffected;
        }

        public override object? ExecuteScalar()
        {
            using var _ = BeginExecution(out var info);
            object? result;
            try
            {
                result = _innerCommand.ExecuteScalar();
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.NotifyCommandException(info);
                throw;
            }
            info.End();
            _traceHandler.OnCommandExecuted(info);
            return result;
        }

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            using var _ = BeginExecution(out var info);
            var connection = _connection;
            DbDataReader innerReader;
            try
            {
                innerReader = _innerCommand.ExecuteReader(behavior);
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.NotifyCommandException(info);
                throw;
            }
            info.End();
            NotifyReaderExecuted(info, innerReader, behavior, connection);
            return new TracingDataReader(innerReader, _context, info.ExecutionId, info.BatchExecutionId, _stopwatchFactory(), behavior, connection);
        }

#if !NET35
        public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken)
        {
            using var _ = BeginExecution(out var info);
            int recordsAffected;
            try
            {
                recordsAffected = await _innerCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                info.RecordsAffected = recordsAffected;
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.NotifyCommandException(info);
                throw;
            }
            info.End();
            _traceHandler.OnCommandExecuted(info);
            return recordsAffected;
        }

        public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
        {
            using var _ = BeginExecution(out var info);
            object? result;
            try
            {
                result = await _innerCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.NotifyCommandException(info);
                throw;
            }
            info.End();
            _traceHandler.OnCommandExecuted(info);
            return result;
        }

        protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken)
        {
            using var _ = BeginExecution(out var info);
            var connection = _connection;
            DbDataReader innerReader;
            try
            {
                innerReader = await _innerCommand.ExecuteReaderAsync(behavior, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                info.Exception = ex;
                _traceHandler.NotifyCommandException(info);
                throw;
            }
            info.End();
            NotifyReaderExecuted(info, innerReader, behavior, connection);
            return new TracingDataReader(innerReader, _context, info.ExecutionId, info.BatchExecutionId, _stopwatchFactory(), behavior, connection);
        }

#if !NETFRAMEWORK
        public override Task PrepareAsync(CancellationToken cancellationToken = default) => _innerCommand.PrepareAsync(cancellationToken);

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2215")]
        public override async ValueTask DisposeAsync()
        {
            bool anyparam = false;
            if (!_info.IsUsed)
            {
                anyparam = _innerCommand.Parameters.Cast<object>().Any();
                if (!anyparam)
                    _info.CommandText = _innerCommand.CommandText;
            }
            await _innerCommand.DisposeAsync().ConfigureAwait(false);
            // base.DisposeAsync() を呼ぶと base.Dispose() -> this.Dispose(true) が呼ばれるため、 base.Dispose(true) だけ呼んでおく。
            base.Dispose(true);
            // dispose check
            GC.SuppressFinalize(this);
            if (!_info.IsUsed && !anyparam)
                _traceHandler.OnUnusedObjectDetected(_info);
        }
#endif
#endif

        protected override void Dispose(bool disposing)
        {
            // ループの外側で複数コマンドを定義し、ループ内で対象データがなく使用されないことがある。
            // パラメータがあれば使用されたこととする。
            bool anyparam = false;
            if (disposing)
            {
                if (!_info.IsUsed)
                {
                    anyparam = _innerCommand.Parameters.Cast<object>().Any();
                    if (!anyparam)
                        _info.CommandText = _innerCommand.CommandText;
                }
                _innerCommand.Dispose();
            }

            base.Dispose(disposing);

            if (disposing)
            {
                // dispose check
                GC.SuppressFinalize(this);
                // finalizer で例外を発生させるとプロセスが終了するため、 unused は disposing の時のみ通知するようにする。
                if (!_info.IsUsed && !anyparam)
                    _traceHandler.OnUnusedObjectDetected(_info);
            }
        }

        //

        internal void Used()
        {
            _info.Used();
            _connection?.Info.Used();
            _transaction?.Info.Used();
        }

        internal DbCommand GetInnerCommand()
        {
            Used();
            return _innerCommand;
        }

        internal CommandExecutionInfo.Disposer BeginExecution(out CommandExecutionInfo info, [CallerMemberName] string methodName = "")
        {
            Used();
            var callerMethod = DataAccessTrace.GetCallerMethod(2 /* 3 */, _context);
            info = new CommandExecutionInfo(_info, _connection?.Info, _transaction?.Info, _innerCommand.CommandText, _innerCommand.CommandType, _innerCommand.Parameters
                , methodName, callerMethod, _context, _stopwatchFactory());
            var disposer = info.GetDisposer();
            try
            {
                _traceHandler.OnCommandExecuting(info);
                info.Begin();
            }
            catch
            {
                disposer.Dispose();
                throw;
            }
            return disposer;
        }

        // ハンドラーで例外が発生した場合、呼び出し元に DataReader が返らず破棄できなくなるため、ここで破棄する。
        // 破棄時の例外は無視し、きっかけとなったハンドラーの例外を伝える。
        private void NotifyReaderExecuted(CommandExecutionInfo info, DbDataReader innerReader, CommandBehavior behavior, TracingConnection? connection)
        {
            try
            {
                _traceHandler.OnCommandExecuted(info);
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
        ~TracingCommand()
        {
            try
            {
                _traceHandler.OnDisposeLeakDetected(_info);
            }
            catch { }
        }
    }
}
