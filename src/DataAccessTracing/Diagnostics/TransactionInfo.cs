using System.Data;
using System.Reflection;
using DataAccessTracing.Monitoring;

namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides information about a database transaction.
    /// </summary>
    public sealed class TransactionInfo : DbObjectInfo
    {
        /// <summary>
        /// Gets information about the connection associated with the transaction.
        /// </summary>
        public ConnectionInfo ConnectionInfo { get; }

        /// <summary>
        /// Gets the isolation level of the transaction.
        /// </summary>
        public IsolationLevel IsolationLevel { get; }

        /// <summary>
        /// Gets the duration of the transaction.
        /// </summary>
        /// <remarks>
        /// This value represents the elapsed time between beginning and completing the transaction.
        /// </remarks>
        public TimeSpan Duration => _sw.Elapsed;

        private readonly IStopwatch _sw;

        internal TransactionInfo(MethodBase? creationMethod, ConnectionInfo connectionInfo, IsolationLevel isolationLevel, IStopwatch stopwatch) : base(DbObjectKind.Transaction, creationMethod)
        {
            ConnectionInfo = connectionInfo;
            IsolationLevel = isolationLevel;
            _sw = stopwatch;
        }

        private Guid _beginConnectionId;
        // 開始時の接続が Close されずに Open のまま続いているか。
        // Close されると、終了していないトランザクションはプロバイダーによってロールバックされる。
        internal bool IsConnectionOpenSinceBegin => ConnectionInfo.IsOpen && ConnectionInfo.ConnectionId == _beginConnectionId;

        internal void Begin()
        {
            _beginConnectionId = ConnectionInfo.ConnectionId;
            _sw.Start();
        }

        internal void End() => _sw.Stop();
    }
}
