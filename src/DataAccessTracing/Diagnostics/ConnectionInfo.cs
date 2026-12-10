using System.Reflection;
using DataAccessTracing.Monitoring;

namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides information about a database connection.
    /// </summary>
    public sealed class ConnectionInfo : DbObjectInfo
    {
        /// <summary>
        /// Gets the unique identifier of the connection.
        /// </summary>
        public Guid ConnectionId { get; private set; }

        /// <summary>
        /// Gets the method that opened the connection.
        /// </summary>
        /// <remarks>
        /// This property is <see langword="null"/> if the connection was not opened through the tracing connection,
        /// such as when it was already open when wrapped, or if the calling method cannot be determined.
        /// </remarks>
        public MethodBase? OpenMethod { get; private set; }

        /// <summary>
        /// Gets the duration for which the connection was open.
        /// </summary>
        /// <remarks>
        /// This value represents the elapsed time between opening and closing the connection.
        /// </remarks>
        public TimeSpan Duration => _sw.Elapsed;

        private readonly IStopwatch _sw;

        internal ConnectionInfo(TracingContext context, IStopwatch stopwatch) : base(DbObjectKind.Connection, context)
        {
            _sw = stopwatch;
        }

        // 長時間トランザクションの監視で、タイマーのスレッドから参照される。
        private volatile bool _isOpen;
        internal bool IsOpen => _isOpen;

        // 新しく割り当てた ConnectionId を返す。
        internal Guid Open(MethodBase? openMethod)
        {
            var connectionId = Guid.NewGuid();
            ConnectionId = connectionId;
            OpenMethod = openMethod;
            _sw.Reset();
            _isOpen = true;
            return connectionId;
        }

        internal void Start() => _sw.Start();

        internal void Close()
        {
            _isOpen = false;
            _sw.Stop();
        }
    }
}
