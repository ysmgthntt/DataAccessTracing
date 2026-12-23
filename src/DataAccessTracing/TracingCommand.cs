using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Internal;
using DataAccessTracing.Monitoring;

namespace DataAccessTracing
{
    internal sealed class TracingCommand : DbCommand
    {
        private readonly DbCommand _innerCommand;
        private readonly DataAccessTraceHandler _traceHandler;
        private TracingConnection? _connection;
        private TracingTransaction? _transaction;
        private readonly TracingContext _context;
        private readonly CommandInfo _info;

        internal TracingCommand(DbCommand innerCommand, TracingContext context, TracingConnection? connection)
        {
            _innerCommand = innerCommand;
            _traceHandler = context.TraceHandler;
            _connection = connection;
            _context = context;
            _info = new(context);
        }

        // for Test
        internal TracingCommand(DbCommand innerCommand, DataAccessTraceHandler traceHandler, TracingConnection? connection = null, Func<IStopwatch>? stopwatchFactory = null)
            : this(innerCommand, new TracingContext(traceHandler, stopwatchFactory: stopwatchFactory), connection)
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
                    DbConnection connection => TracingConnection.Wrap(connection, _context),
                    null => null,
                };
                _innerCommand.Connection = tracingConnection?.InnerConnection;
                _connection = tracingConnection;
            }
        }

        protected override DbParameterCollection DbParameterCollection => _innerCommand.Parameters;

        protected override DbTransaction? DbTransaction
        {
            // SqlCommand は完了したトランザクションを null に戻すため、内部のコマンドに合わせる。
            get => _innerCommand.Transaction is null ? null : _transaction;
            set
            {
                var tracingTransaction = value switch
                {
                    TracingTransaction transaction => transaction,
                    DbTransaction transaction => TracingTransaction.Wrap(transaction, _context, _connection),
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
            using var _ = BeginExecution(out var info, isQuery: false);
            int recordsAffected;
            try
            {
                recordsAffected = _innerCommand.ExecuteNonQuery();
                info.RecordsAffected = recordsAffected;
            }
            catch (Exception ex)
            {
                _traceHandler.NotifyCommandException(info, ex);
                throw;
            }
            _traceHandler.NotifyCommandExecuted(info);
            return recordsAffected;
        }

        public override object? ExecuteScalar()
        {
            using var _ = BeginExecution(out var info, isQuery: true);
            object? result;
            try
            {
                result = _innerCommand.ExecuteScalar();
            }
            catch (Exception ex)
            {
                _traceHandler.NotifyCommandException(info, ex);
                throw;
            }
            _traceHandler.NotifyCommandExecuted(info);
            return result;
        }

#if REPEATED_QUERY_DETECTION
        // 現在のスレッドで、ラッパーのコマンドを使う DataAdapter の Update を実行中か (内部のアダプターに行ごとのイベントがない場合だけ)。
        // Update で呼ばれる ExecuteReader は、 N+1 問題の検出でクエリとして数えない。
        // 実行するコマンドは RowUpdating で差し替えられることがあるため、コマンドごとではなく、同期で実行される Update のスレッドに持つ。
        // そのため、 RowUpdating / RowUpdated のハンドラーで実行した別のコマンドの ExecuteReader も数えない (ExecuteScalar は数える)。
        // ハンドラーで行ごとに取得するのは採番値 (SELECT @@IDENTITY) などで、 ExecuteReader を使うことはまれなため、許容する。
        [field: ThreadStatic]
        internal static bool IsExecutingUpdate { get; set; }
#endif

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
#if REPEATED_QUERY_DETECTION
            using var _ = BeginExecution(out var info, isQuery: !IsExecutingUpdate);
#else
            using var _ = BeginExecution(out var info, isQuery: true);
#endif
            var connection = _connection;
            DbDataReader innerReader;
            try
            {
                innerReader = _innerCommand.ExecuteReader(behavior);
            }
            catch (Exception ex)
            {
                _traceHandler.NotifyCommandException(info, ex);
                throw;
            }
            NotifyReaderExecuted(info, innerReader, behavior, connection);
            return new TracingDataReader(innerReader, _context, info.CallerMethod, info.ExecutionId, info.BatchExecutionId, behavior, connection);
        }

#if !NET35
        public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken)
        {
            using var _ = BeginExecution(out var info, isQuery: false);
            int recordsAffected;
            try
            {
                recordsAffected = await _innerCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                info.RecordsAffected = recordsAffected;
            }
            catch (Exception ex)
            {
                _traceHandler.NotifyCommandException(info, ex);
                throw;
            }
            _traceHandler.NotifyCommandExecuted(info);
            return recordsAffected;
        }

        public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
        {
            using var _ = BeginExecution(out var info, isQuery: true);
            object? result;
            try
            {
                result = await _innerCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _traceHandler.NotifyCommandException(info, ex);
                throw;
            }
            _traceHandler.NotifyCommandExecuted(info);
            return result;
        }

        protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken)
        {
            using var _ = BeginExecution(out var info, isQuery: true);
            var connection = _connection;
            DbDataReader innerReader;
            try
            {
                innerReader = await _innerCommand.ExecuteReaderAsync(behavior, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _traceHandler.NotifyCommandException(info, ex);
                throw;
            }
            NotifyReaderExecuted(info, innerReader, behavior, connection);
            // 内部のコマンドの処理が中断すると、再開後のスタックには呼び出し元のフレームがないため、await の前に取得した呼び出し元を使う。
            return new TracingDataReader(innerReader, _context, info.CallerMethod, info.ExecutionId, info.BatchExecutionId, behavior, connection);
        }

#if !NETFRAMEWORK
        public override Task PrepareAsync(CancellationToken cancellationToken = default) => _innerCommand.PrepareAsync(cancellationToken);

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2215")]
        public override async ValueTask DisposeAsync()
        {
            bool unused = PrepareUnusedNotification();
            await _innerCommand.DisposeAsync().ConfigureAwait(false);
            // base.DisposeAsync() を呼ぶと base.Dispose() -> this.Dispose(true) が呼ばれるため、 base.Dispose(true) だけ呼んでおく。
            base.Dispose(true);
            CompleteDispose(unused);
        }
#endif
#endif

        protected override void Dispose(bool disposing)
        {
            bool unused = false;
            if (disposing)
            {
                unused = PrepareUnusedNotification();
                _innerCommand.Dispose();
            }

            base.Dispose(disposing);

            // finalizer で例外を発生させるとプロセスが終了するため、 unused は disposing の時のみ通知するようにする。
            if (disposing)
                CompleteDispose(unused);
        }

        private bool PrepareUnusedNotification()
        {
            // 未使用なら、通知用に Dispose 前の CommandText を保存して true を返す。
            // ループの外側で複数コマンドを定義し、ループ内で対象データがなく使用されないことがある。
            // パラメータがあれば使用されたこととする。
            if (_info.IsUsed || _innerCommand.Parameters.Count > 0)
                return false;
            _info.CommandText = _innerCommand.CommandText;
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

        // 実行に使われるトランザクション。完了したトランザクションは、プロバイダーによっては Transaction に残るが、実行には使われない。
        // 接続の Close で暗黙にロールバックされたものも除く。生のトランザクションを利用者が直接 Commit した場合は、
        // SqlClient のように内部のコマンドが null に戻さない限り、完了を判別できない。
        internal TracingTransaction? ActiveTransaction
            => _transaction is { IsCompleted: false, Info.IsConnectionOpenSinceBegin: true } && _innerCommand.Transaction is not null ? _transaction : null;

        internal void Used()
        {
            _info.Used();
            _connection?.Info.Used();
            ActiveTransaction?.Info.Used();
        }

        internal DbCommand GetInnerCommand()
        {
            Used();
            return _innerCommand;
        }

        internal TracingContext Context => _context;

        internal bool Wraps(IDbCommand command) => _innerCommand == command;

        // isQuery: N+1 問題の検出で数えるクエリ (ExecuteReader、 ExecuteScalar、 DataAdapter の Fill など) か。
        internal CommandExecutionInfo CreateExecutionInfo(string methodName, MethodBase? callerMethod, bool isQuery)
            => new(_info, _connection?.Info, ActiveTransaction?.Info, _innerCommand.CommandText, _innerCommand.CommandType, _innerCommand.Parameters,
                methodName, callerMethod, _context, _context.StopwatchFactory(), isQuery: isQuery);

        internal CommandExecutionInfo.Disposer BeginExecution(out CommandExecutionInfo info, bool isQuery, [CallerMemberName] string methodName = "")
        {
            Used();
            var callerMethod = CallerMethodResolver.GetCallerMethod(2 /* 3 */, _context);
            info = CreateExecutionInfo(methodName, callerMethod, isQuery);
            var disposer = info.GetDisposer();
            try
            {
                _traceHandler.NotifyCommandExecuting(info);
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
                _traceHandler.NotifyCommandExecuted(info);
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
        ~TracingCommand() => DataAccessTraceHandler.NotifyDisposeLeak(_traceHandler, _info);
    }
}
