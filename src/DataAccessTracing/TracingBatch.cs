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
                _transaction = value as TracingTransaction;
                _innerBatch.Transaction = _transaction?.InnerTransaction;
            }
        }

        protected override DbBatchCommand CreateDbBatchCommand() => _innerBatch.CreateBatchCommand();

        public override void Cancel() => _innerBatch.Cancel();

        public override void Prepare() => _innerBatch.Prepare();

        public override Task PrepareAsync(CancellationToken cancellationToken = default) => _innerBatch.PrepareAsync(cancellationToken);

        public override int ExecuteNonQuery()
        {
            using var _ = BeginExecution(out var infoArray);
            int recordsAffected;
            try
            {
                recordsAffected = _innerBatch.ExecuteNonQuery();
                SetRecordsAffected(infoArray);
            }
            catch (Exception ex)
            {
                OnException(infoArray, ex);
                throw;
            }
            OnExecuted(infoArray);
            return recordsAffected;
        }

        public override object? ExecuteScalar()
        {
            using var _ = BeginExecution(out var infoArray);
            object? result;
            try
            {
                result = _innerBatch.ExecuteScalar();
            }
            catch (Exception ex)
            {
                OnException(infoArray, ex);
                throw;
            }
            OnExecuted(infoArray);
            return result;
        }

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            using var _ = BeginExecution(out var infoArray);
            DbDataReader innerReader;
            try
            {
                innerReader = _innerBatch.ExecuteReader(behavior);
            }
            catch (Exception ex)
            {
                OnException(infoArray, ex);
                throw;
            }
            OnExecuted(infoArray);
            return new TracingDataReader(innerReader, _traceHandler, GetReaderExecutionId(infoArray), _stopwatchFactory(), behavior, _connection);
        }

        public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken = default)
        {
            using var _ = BeginExecution(out var infoArray);
            int recordsAffected;
            try
            {
                recordsAffected = await _innerBatch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                SetRecordsAffected(infoArray);
            }
            catch (Exception ex)
            {
                OnException(infoArray, ex);
                throw;
            }
            OnExecuted(infoArray);
            return recordsAffected;
        }

        public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken = default)
        {
            using var _ = BeginExecution(out var infoArray);
            object? result;
            try
            {
                result = await _innerBatch.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                OnException(infoArray, ex);
                throw;
            }
            OnExecuted(infoArray);
            return result;
        }

        protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken)
        {
            using var _ = BeginExecution(out var infoArray);
            DbDataReader innerReader;
            try
            {
                innerReader = await _innerBatch.ExecuteReaderAsync(behavior, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                OnException(infoArray, ex);
                throw;
            }
            OnExecuted(infoArray);
            return new TracingDataReader(innerReader, _traceHandler, GetReaderExecutionId(infoArray), _stopwatchFactory(), behavior, _connection);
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

        private ExecutionDisposer BeginExecution(out CommandExecutionInfo[] infoArray, [CallerMemberName] string methodName = "")
        {
            Used();
            var commands = _innerBatch.BatchCommands;
            infoArray = new CommandExecutionInfo[commands.Count];
            for (int i = 0; i < infoArray.Length; i++)
            {
                var command = commands[i];
                infoArray[i] = new CommandExecutionInfo(_info, _connection?.Info, _transaction?.Info, command.CommandText, command.CommandType, command.Parameters, methodName,
                    _traceHandler, _isParameterValidationEnabled, _stopwatchFactory(), isInBatch: true);
            }
            var disposer = new ExecutionDisposer(infoArray);
            try
            {
                foreach (var info in infoArray)
                {
                    _traceHandler.OnCommandExecuting(info);
                    info.Begin();
                }
            }
            catch
            {
                disposer.Dispose();
                throw;
            }
            return disposer;
        }

        private void SetRecordsAffected(CommandExecutionInfo[] infoArray)
        {
            var commands = _innerBatch.BatchCommands;
            for (int i = 0; i < infoArray.Length; i++)
                infoArray[i].RecordsAffected = commands[i].RecordsAffected;
        }

        private void OnExecuted(CommandExecutionInfo[] infoArray)
        {
            foreach (var info in infoArray)
                info.End();
            foreach (var info in infoArray)
                _traceHandler.OnCommandExecuted(info);
        }

        private void OnException(CommandExecutionInfo[] infoArray, Exception ex)
        {
            foreach (var info in infoArray)
            {
                info.Exception = ex;
                _traceHandler.OnCommandException(info);
            }
        }

        // リーダーはバッチ全体で一つのため、先頭のコマンドの ExecutionId を使用する。
        private static Guid GetReaderExecutionId(CommandExecutionInfo[] infoArray)
            => infoArray.Length > 0 ? infoArray[0].ExecutionId : Guid.NewGuid();

        private readonly struct ExecutionDisposer(CommandExecutionInfo[] infoArray) : IDisposable
        {
            public void Dispose()
            {
                foreach (var info in infoArray)
                    info.Dispose();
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
