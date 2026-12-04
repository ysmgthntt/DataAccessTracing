using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    internal sealed class TracingTransaction : DbTransaction
    {
        private readonly DbTransaction _innerTransaction;
        private readonly DataAccessTraceHandler _traceHandler;
        private readonly TracingConnection? _connection;
        private readonly TransactionInfo _info;

        internal TransactionInfo Info => _info;

        internal TracingTransaction(DbTransaction innerTransaction, TracingContext context, TracingConnection? connection, IStopwatch stopwatch, bool beginTrans = true)
        {
            _innerTransaction = innerTransaction;
            _traceHandler = context.TraceHandler;
            _connection = connection;

#if !NETFRAMEWORK
            var isolationLevel = _innerTransaction.IsolationLevel;
#else
            // OracleTransaction の IsolationLevel を取得すると NullReferenceException が発生する。
            var isolationLevel
                = _innerTransaction.GetType().FullName == "System.Data.OracleClient.OracleTransaction" ? IsolationLevel.ReadCommitted
                : _innerTransaction.IsolationLevel;
#endif

            _info = new TransactionInfo(context, connection?.Info ?? new ConnectionInfo(context, stopwatch), isolationLevel, stopwatch);

            if (beginTrans)
                _traceHandler.OnBeginTransaction(_info);
            _info.Begin();
        }

        // For Test
        internal TracingTransaction(DbTransaction innerTransaction, DataAccessTraceHandler traceHandler, TracingConnection? connection, IStopwatch stopwatch)
            : this(innerTransaction, new TracingContext(traceHandler, false), connection, stopwatch, true)
        { }

        internal DbTransaction InnerTransaction => _innerTransaction;

        internal static TracingTransaction Wrap(DbTransaction innerTransaction, TracingContext context,
            TracingConnection? assignedConnection, Func<IStopwatch> stopwatchFactory)
        {
            var innerConnection = innerTransaction.Connection;
            var tracingConnection = innerConnection is null ? null
                : assignedConnection?.InnerConnection == innerConnection ? assignedConnection
                : TracingConnection.Wrap(innerConnection, context, stopwatchFactory);
            var tracingTransaction = new TracingTransaction(innerTransaction, context, tracingConnection, stopwatchFactory(), beginTrans: false);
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
            _info.End();
            _traceHandler.OnCommitTransaction(_info);
        }

        public override void Rollback()
        {
            _innerTransaction.Rollback();
            _info.End();
            _traceHandler.OnRollbackTransaction(_info);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _innerTransaction.Dispose();
                _info.End();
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
            _info.End();
            _traceHandler.OnCommitTransaction(_info);
        }

        public override async Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            await _innerTransaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            _info.End();
            _traceHandler.OnRollbackTransaction(_info);
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2215")]
        public override async ValueTask DisposeAsync()
        {
            await _innerTransaction.DisposeAsync().ConfigureAwait(false);
            _info.End();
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

        // dispose check
        ~TracingTransaction()
        {
            try
            {
                _traceHandler.OnDisposeLeakDetected(_info);
            }
            catch { }
        }
    }
}
