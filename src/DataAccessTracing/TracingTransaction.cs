using System.Data;
using System.Data.Common;
using System.Reflection;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    internal sealed class TracingTransaction : DbTransaction
    {
        private readonly DbTransaction _innerTransaction;
        private readonly DataAccessTraceHandler _traceHandler;
        private readonly TracingConnection? _connection;
        private readonly TransactionInfo _info;
        private readonly ThresholdWatch<TransactionInfo>? _longRunningWatch;

        internal TransactionInfo Info => _info;

        internal TracingTransaction(DbTransaction innerTransaction, TracingContext context, MethodBase? creationMethod, TracingConnection? connection, IStopwatch stopwatch, bool beginTrans = true,
            ITimerScheduler? timerScheduler = null)
        {
            _innerTransaction = innerTransaction;
            _traceHandler = context.TraceHandler;
            _connection = connection;

            try
            {
#if !NETFRAMEWORK
                var isolationLevel = _innerTransaction.IsolationLevel;
#else
                // OracleTransaction の IsolationLevel を取得すると NullReferenceException が発生する。
                var isolationLevel
                    = _innerTransaction.GetType().FullName == "System.Data.OracleClient.OracleTransaction" ? IsolationLevel.ReadCommitted
                    : _innerTransaction.IsolationLevel;
#endif

                _info = new TransactionInfo(creationMethod, connection?.Info ?? new ConnectionInfo(context, stopwatch), isolationLevel, stopwatch);

                if (beginTrans)
                    _traceHandler.OnBeginTransaction(_info);
            }
            catch
            {
                // IsolationLevel の取得や OnBeginTransaction で例外が発生した場合。
                // 呼び出し元はインスタンスを受け取れず Dispose できないため、Dispose 漏れとして通知しない。
                GC.SuppressFinalize(this);
                throw;
            }
            _info.Begin();

            // Wrap で作成した場合は Commit / Rollback を捕捉できないため監視しない。
            // TimeSpan.Zero の場合は長時間トランザクションの監視を行わない。
            var threshold = context.LongRunningTransactionThreshold;
            if (beginTrans && threshold != TimeSpan.Zero)
            {
                _longRunningWatch = ThresholdWatch<TransactionInfo>.Start(_traceHandler, _info, static (handler, info) =>
                {
                    // 終了しないまま接続が Close された場合は、ロールバックされているため通知しない。
                    if (info.IsConnectionOpenSinceBegin)
                        handler.OnLongRunningTransactionDetected(info);
                }, threshold, timerScheduler ?? SystemTimerScheduler.Instance);
            }
        }

        internal DbTransaction InnerTransaction => _innerTransaction;

        internal static TracingTransaction Wrap(DbTransaction innerTransaction, TracingContext context,
            TracingConnection? assignedConnection, Func<IStopwatch> stopwatchFactory)
        {
            var innerConnection = innerTransaction.Connection;
            var tracingConnection = innerConnection is null ? null
                : assignedConnection?.InnerConnection == innerConnection ? assignedConnection
                : TracingConnection.Wrap(innerConnection, context, stopwatchFactory);
            var tracingTransaction = new TracingTransaction(innerTransaction, context, DataAccessTrace.GetCallerMethod(2, context), tracingConnection, stopwatchFactory(), beginTrans: false);
            //  自動生成した TracingTransaction は、元の Transaction を利用者が Dispose しても、その TracingTransaction 自体は Dispose されない。
            // そのため、実際には元の Transaction を適切に破棄していても、 Dispose 漏れと検出してしまう。
            GC.SuppressFinalize(tracingTransaction);
            return tracingTransaction;
        }

        //

        public override IsolationLevel IsolationLevel => _innerTransaction.IsolationLevel;

        protected override DbConnection? DbConnection => _connection;

        public override void Commit()
        {
            _innerTransaction.Commit();
            EndTransaction();
            _traceHandler.OnCommitTransaction(_info);
        }

        public override void Rollback()
        {
            _innerTransaction.Rollback();
            EndTransaction();
            _traceHandler.OnRollbackTransaction(_info);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _innerTransaction.Dispose();
                EndTransaction();
            }

            base.Dispose(disposing);

            if (disposing)
            {
                // dispose check
                GC.SuppressFinalize(this);
                // finalizer で例外を発生させるとプロセスが終了するため、 unused は disposing の時のみ通知するようにする。
                // DbTransaction は Component ではないため、現状ランタイムから disposing == false で呼ばれることはない。
                if (!_info.IsUsed)
                    _traceHandler.OnUnusedObjectDetected(_info);
            }
        }

        //

#if !NETFRAMEWORK
        public override async Task CommitAsync(CancellationToken cancellationToken = default)
        {
            await _innerTransaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            EndTransaction();
            _traceHandler.OnCommitTransaction(_info);
        }

        public override async Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            await _innerTransaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            EndTransaction();
            _traceHandler.OnRollbackTransaction(_info);
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2215")]
        public override async ValueTask DisposeAsync()
        {
            await _innerTransaction.DisposeAsync().ConfigureAwait(false);
            EndTransaction();
            // base.DisposeAsync() を呼ぶと base.Dispose() -> this.Dispose(true) が呼ばれるため、 base.Dispose(true) だけ呼んでおく。
            base.Dispose(true);
            // dispose check
            GC.SuppressFinalize(this);
            if (!_info.IsUsed)
                _traceHandler.OnUnusedObjectDetected(_info);
        }
#endif

#if NET
        public override bool SupportsSavepoints => _innerTransaction.SupportsSavepoints;

        public override void Save(string savepointName) => _innerTransaction.Save(savepointName);

        public override void Rollback(string savepointName) => _innerTransaction.Rollback(savepointName);

        public override void Release(string savepointName) => _innerTransaction.Release(savepointName);

        public override Task SaveAsync(string savepointName, CancellationToken cancellationToken = default) => _innerTransaction.SaveAsync(savepointName, cancellationToken);

        public override Task RollbackAsync(string savepointName, CancellationToken cancellationToken = default) => _innerTransaction.RollbackAsync(savepointName, cancellationToken);

        public override Task ReleaseAsync(string savepointName, CancellationToken cancellationToken = default) => _innerTransaction.ReleaseAsync(savepointName, cancellationToken);
#endif

        //

        private void EndTransaction()
        {
            _longRunningWatch?.Stop();
            _info.End();
        }

        // dispose check
        ~TracingTransaction()
        {
            // 終了しないまま回収された場合、 Dispose 漏れとして通知するため、長時間トランザクションの監視は停止する。
            _longRunningWatch?.Stop();
            DataAccessTraceHandler.NotifyDisposeLeak(_traceHandler, _info);
        }
    }
}
