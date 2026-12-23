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
        /// Gets the identifier assigned each time the connection is opened.
        /// </summary>
        /// <remarks>
        /// A new value is assigned on every open, so it distinguishes each period from opening to closing of the same connection object.
        /// It is <see cref="Guid.Empty"/> before the connection is first opened, and keeps the last value after the connection is closed.
        /// To identify the connection object itself, use <see cref="DbObjectInfo.Id"/>, which does not change.
        /// </remarks>
        public Guid ConnectionId { get; private set; }

        /// <summary>
        /// Gets the method that opened the connection.
        /// </summary>
        /// <remarks>
        /// This property is <see langword="null"/> if the connection was not opened through the tracing connection,
        /// such as when it was already open when wrapped, if the calling method cannot be determined,
        /// or if <see cref="DataAccessTracingOptions.IsCallerMethodCaptureEnabled"/> is <see langword="false"/>.
        /// </remarks>
        public MethodBase? OpenMethod { get; private set; }

        /// <summary>
        /// Gets the data source to which the connection was opened, as reported by the provider.
        /// </summary>
        /// <remarks>
        /// The value is captured each time the connection is opened, and is kept after the connection is closed.
        /// Its content depends on the provider, such as a server name, a URL, or a file path, and it can be empty.
        /// It is <see langword="null"/> before the connection is first opened, or if the provider threw an exception when it was read.
        /// </remarks>
        public string? DataSource { get; private set; }

        /// <summary>
        /// Gets the name of the database that was current when the connection was opened, as reported by the provider.
        /// </summary>
        /// <remarks>
        /// The value is captured and kept in the same way as <see cref="DataSource"/>, so it does not change if the database is switched while the connection is open.
        /// Not all providers report a meaningful name. For example, it is empty for ODP.NET and always <c>main</c> for SQLite.
        /// It is <see langword="null"/> before the connection is first opened, or if the provider threw an exception when it was read.
        /// </remarks>
        public string? Database { get; private set; }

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

#if REPEATED_QUERY_DETECTION
        // N+1 問題の検出で、スコープの外のクエリを数える。 Open から Close までの間だけ数える。
        private RepeatedQueryCounter? _repeatedQueryCounter;

        // 閉じている場合は null を返す。検出が無効の場合は作成しないよう、最初に数えるときに作成する。
        // スコープと違い Interlocked で作成しないのは、 ADO.NET の接続は複数のスレッドから同時に使わない前提で、
        // 数えるのは実行を開始するときの同期部分のため (MARS で非同期に並行実行しても、数える処理は順に動く)。
        internal RepeatedQueryCounter? RepeatedQueryCounter
            => _isOpen ? _repeatedQueryCounter ??= new() : null;
#endif

        // 新しく割り当てた ConnectionId を返す。
        internal Guid Open(MethodBase? openMethod, string? dataSource = null, string? database = null)
        {
            var connectionId = Guid.NewGuid();
            ConnectionId = connectionId;
            OpenMethod = openMethod;
            DataSource = dataSource;
            Database = database;
            _sw.Reset();
#if REPEATED_QUERY_DETECTION
            // Close が通知されずに再度 Open が通知された場合も、前回の回数を引き継がない。
            _repeatedQueryCounter = null;
#endif
            _isOpen = true;
            return connectionId;
        }

        internal void Start() => _sw.Start();

        internal void Close()
        {
            _isOpen = false;
#if REPEATED_QUERY_DETECTION
            _repeatedQueryCounter = null;
#endif
            _sw.Stop();
        }
    }
}
