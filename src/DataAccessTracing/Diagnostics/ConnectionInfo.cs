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

#if REPEATED_COMMAND_DETECTION
        // N+1 問題の検出で、スコープの外のクエリを数える。 Open から Close までの間だけ数える。
        private RepeatedCommandCounter? _repeatedCommandCounter;

        // 閉じている場合は null を返す。検出が無効の場合は作成しないよう、最初に数えるときに作成する。
        internal RepeatedCommandCounter? RepeatedCommandCounter
            => _isOpen ? _repeatedCommandCounter ??= new() : null;
#endif

        // 新しく割り当てた ConnectionId を返す。
        internal Guid Open(MethodBase? openMethod)
        {
            var connectionId = Guid.NewGuid();
            ConnectionId = connectionId;
            OpenMethod = openMethod;
            _sw.Reset();
#if REPEATED_COMMAND_DETECTION
            // Close が通知されずに再度 Open が通知された場合も、前回の回数を引き継がない。
            _repeatedCommandCounter = null;
#endif
            _isOpen = true;
            return connectionId;
        }

        internal void Start() => _sw.Start();

        internal void Close()
        {
            _isOpen = false;
#if REPEATED_COMMAND_DETECTION
            _repeatedCommandCounter = null;
#endif
            _sw.Stop();
        }
    }
}
