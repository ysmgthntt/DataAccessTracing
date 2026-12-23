using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Transactions;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Internal;
using DataAccessTracing.Monitoring;

namespace DataAccessTracing
{
    internal sealed class TracingConnection : DbConnection
    {
        private readonly DbConnection _innerConnection;
        private readonly DataAccessTraceHandler _traceHandler;
        private TracingProviderFactory? _factory;
        private readonly TracingContext _context;
        private ThresholdWatch<ConnectionInfo>? _openWatch;
        // Open 通知は内部の接続の StateChange から呼ばれ、そこではプロバイダーのフレームを呼び出し元と誤認するため、
        // Open / OpenAsync の入口で取得しておき、 Open 通知時に使う。 Open / OpenAsync の完了時に消す。
        private MethodBase? _openMethod;
        // 同時に開いている接続数を数えない場合は null。
        private readonly OpenConnectionCounter? _openConnectionCounter;
        // 接続数に加えたか。 ConnectionInfo.IsOpen で代用すると _info.Open / Close の呼び出し順に依存するため、増減の対応を保証するために別に持つ。
        private bool _isCountedAsOpen;

        private readonly ConnectionInfo _info;

        internal ConnectionInfo Info => _info;

        internal TracingConnection(DbConnection innerConnection, TracingContext context, TracingProviderFactory? factory, bool isWrapped = false)
        {
            _innerConnection = innerConnection;
            _traceHandler = context.TraceHandler;
            _factory = factory;
            _context = context;
            _info = new(context, context.StopwatchFactory());
            // Wrap で作成した場合は、ファイナライザーが抑止され、同じ接続を何度も Wrap できるため、正しく数えられない。
            _openConnectionCounter = isWrapped ? null : context.OpenConnectionCounter;

            if (innerConnection.State == ConnectionState.Open)
            {
                try
                {
                    OpenConnection();
                }
                catch
                {
                    // OnConnectionOpened などで例外が発生した場合。呼び出し元はインスタンスを受け取れず Dispose できないため、
                    // Dispose 漏れとして通知せず、ファイナライザーの代わりに監視の停止と接続数の戻しを行う。
                    StopOpenWatch();
                    UncountOpen();
                    GC.SuppressFinalize(this);
                    throw;
                }
            }

            innerConnection.StateChange += InnerConnection_StateChange;
        }

        // for Test
        internal TracingConnection(DbConnection innerConnection, DataAccessTraceHandler traceHandler, Func<IStopwatch>? stopwatchFactory = null)
            : this(innerConnection, new TracingContext(traceHandler, stopwatchFactory: stopwatchFactory), null)
        { }

        internal DbConnection InnerConnection => _innerConnection;

        internal static TracingConnection Wrap(DbConnection innerConnection, TracingContext context)
        {
            // Wrap で作成した TracingConnection は Dispose されないため、 innerConnection.StateChange の購読が解除されない。
            // 同じ接続を何度も Wrap すると、 Open / Close のたびに TracingConnection の数だけ OnConnectionOpened / OnConnectionClosed が通知される。
            // また、 Open 済みの接続を Wrap した時点でも OnConnectionOpened が通知される。
            // TracingConnection は innerConnection が回収されれば一緒に回収されるため、メモリリークにはならない。
            // Command.Connection / Transaction には基本的に TracingConnection 経由のオブジェクトがセットされる想定で、
            // Wrap は生のオブジェクトがセットされた場合の保険のため、通知の重複は許容して現状のままとする。
            var connection = new TracingConnection(innerConnection, context, null, isWrapped: true);
            // The caller owns the original connection and may dispose it without disposing this wrapper.
            GC.SuppressFinalize(connection);
            return connection;
        }

        //

#if NET
        [AllowNull]
#endif
        public override string ConnectionString
        {
            get => _innerConnection.ConnectionString;
            set => _innerConnection.ConnectionString = value;
        }

        public override int ConnectionTimeout => _innerConnection.ConnectionTimeout;

        public override string Database => _innerConnection.Database;

        public override string DataSource => _innerConnection.DataSource;

        public override string ServerVersion => _innerConnection.ServerVersion;

        public override ISite? Site
        {
            get => _innerConnection.Site;
            set => _innerConnection.Site = value;
        }

        public override ConnectionState State => _innerConnection.State;

        protected override DbProviderFactory? DbProviderFactory => _factory ??= CreateTracingProviderFactory();

#if NET35
        private static Func<DbConnection, DbProviderFactory?>? s_getDbProviderFactory;
#endif

        private TracingProviderFactory? CreateTracingProviderFactory()
        {
            DbProviderFactory? innerFactory;
#if !NET35
            innerFactory = DbProviderFactories.GetFactory(_innerConnection);
#else
            if (s_getDbProviderFactory is null)
            {
                MethodInfo getter = typeof(DbConnection).GetProperty(nameof(DbProviderFactory), BindingFlags.NonPublic | BindingFlags.Instance)!.GetGetMethod(nonPublic: true)!;
                s_getDbProviderFactory = (Func<DbConnection, DbProviderFactory?>)Delegate.CreateDelegate(typeof(Func<DbConnection, DbProviderFactory?>), getter);
            }
            innerFactory = s_getDbProviderFactory(_innerConnection);
#endif
            if (innerFactory is null)
                return null;
            return new TracingProviderFactory(innerFactory, _context);
        }

        public override void ChangeDatabase(string databaseName) => _innerConnection.ChangeDatabase(databaseName);

        public override void Close() => _innerConnection.Close();

        public override void Open()
        {
            // 利用者から直接呼ばれるため、このメソッドがインライン化されるとフレーム 1 が利用者のメソッドになる。
            _openMethod = CallerMethodResolver.GetCallerMethod(1, _context);
            try
            {
                _innerConnection.Open();
            }
            finally
            {
                // 内部の接続が直接 Open された場合に、この値を使わないようにする。
                _openMethod = null;
            }
        }

        public override void EnlistTransaction(Transaction? transaction)
        {
            _innerConnection.EnlistTransaction(transaction);
            // System.Transactions のトランザクションはトレースしない。
            // Open 時の自動参加が大半でここでは捕捉しきれず、TransactionInfo も DbTransaction 前提のため。
        }

        public override DataTable GetSchema() => _innerConnection.GetSchema();

        public override DataTable GetSchema(string collectionName) => _innerConnection.GetSchema(collectionName);

        public override DataTable GetSchema(string collectionName, string?[] restrictionValues) => _innerConnection.GetSchema(collectionName, restrictionValues);

        protected override DbTransaction BeginDbTransaction(System.Data.IsolationLevel isolationLevel)
        {
            var creationMethod = CallerMethodResolver.GetCallerMethod(2, _context);
            var innerTransaction = _innerConnection.BeginTransaction(isolationLevel);
            return WrapBegunTransaction(innerTransaction, creationMethod);
        }

        // OnBeginTransaction などで例外が発生した場合、呼び出し元は内部のトランザクションを受け取れず破棄できないため、ここで破棄する。
        // 破棄時の例外は無視し、きっかけとなった例外を伝える。
        private TracingTransaction WrapBegunTransaction(DbTransaction innerTransaction, MethodBase? creationMethod)
        {
            try
            {
                return new TracingTransaction(innerTransaction, _context, creationMethod, this);
            }
            catch
            {
                try
                {
                    innerTransaction.Dispose();
                }
                catch { }
                throw;
            }
        }

        protected override DbCommand CreateDbCommand()
        {
            var innerCommand = _innerConnection.CreateCommand();
            return new TracingCommand(innerCommand, _context, this);
        }

        /* GetService は override しない。 protected で、このクラスは internal sealed のため、外部から呼ばれることがない。
           DbConnection は IServiceProvider を実装しないため、このキャストは必ず InvalidCastException になっていた。
           主要なプロバイダー (SqlClient / Npgsql / Oracle / Odbc / OleDb) も override せず、 Component の実装 (Site に問い合わせる) のままである。
        protected override object? GetService(Type service) => ((IServiceProvider)_innerConnection).GetService(service);
        */

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _innerConnection.Dispose();
                _innerConnection.StateChange -= InnerConnection_StateChange;
            }

            base.Dispose(disposing);

            // finalizer で例外を発生させるとプロセスが終了するため、 unused は disposing の時のみ通知するようにする。
            if (disposing)
                CompleteDispose();
        }

        // Dispose / DisposeAsync の最後に、ファイナライザーを抑止し、未使用なら通知する。
        private void CompleteDispose()
        {
            // 通常は内部の接続の Dispose で StateChange (Close) が発生し、監視の停止と接続数の戻しは済んでいる。
            // Dispose で StateChange を発生させないプロバイダーでも、監視が止まらず接続数が戻らないままにならないよう、ここでも行う。
            StopOpenWatch();
            UncountOpen();
            // dispose check
            GC.SuppressFinalize(this);
            if (!_info.IsUsed)
                _traceHandler.OnUnusedObjectDetected(_info);
        }

#if !NET35
        public override async Task OpenAsync(CancellationToken cancellationToken)
        {
            // Open と同じ理由で 1 を指定する。
            _openMethod = CallerMethodResolver.GetCallerMethod(1, _context);
            try
            {
                // Open 通知 (StateChange) は内部の Task の完了前に行われるため、完了を待ってから消す。
                await _innerConnection.OpenAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // 内部の接続が直接 Open された場合に、この値を使わないようにする。
                _openMethod = null;
            }
        }

#if !NETFRAMEWORK
        public override Task CloseAsync() => _innerConnection.CloseAsync();

        protected override async ValueTask<DbTransaction> BeginDbTransactionAsync(System.Data.IsolationLevel isolationLevel, CancellationToken cancellationToken)
        {
            // 内部の接続の処理が中断すると、再開後のスタックには呼び出し元のフレームがないため、await の前に取得する。
            var creationMethod = CallerMethodResolver.GetCallerMethod(2, _context);
            var innerTransaction = await _innerConnection.BeginTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false);
            return WrapBegunTransaction(innerTransaction, creationMethod);
        }

        public override Task ChangeDatabaseAsync(string databaseName, CancellationToken cancellationToken = default)
            => _innerConnection.ChangeDatabaseAsync(databaseName, cancellationToken);

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2215")]
        public override async ValueTask DisposeAsync()
        {
            await _innerConnection.DisposeAsync().ConfigureAwait(false);
            _innerConnection.StateChange -= InnerConnection_StateChange;
            // base.DisposeAsync() を呼ぶと base.Dispose() -> this.Dispose(true) が呼ばれるため、 base.Dispose(true) だけ呼んでおく。
            base.Dispose(true);
            CompleteDispose();
        }
#endif
#endif

#if NET
        public override bool CanCreateBatch => _innerConnection.CanCreateBatch;

        protected override DbBatch CreateDbBatch()
        {
            var innerBatch = CreateInnerBatch(_innerConnection);
            return new TracingBatch(innerBatch, _context, this);
        }

        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(CreateDbBatch))]
        private static extern DbBatch CreateInnerBatch(DbConnection connection);

        public override Task<DataTable> GetSchemaAsync(CancellationToken cancellationToken = default)
            => _innerConnection.GetSchemaAsync(cancellationToken);

        public override Task<DataTable> GetSchemaAsync(string collectionName, CancellationToken cancellationToken = default)
            => _innerConnection.GetSchemaAsync(collectionName, cancellationToken);

        public override Task<DataTable> GetSchemaAsync(string collectionName, string?[] restrictionValues, CancellationToken cancellationToken = default)
            => _innerConnection.GetSchemaAsync(collectionName, restrictionValues, cancellationToken);
#endif

        //

        private void InnerConnection_StateChange(object sender, StateChangeEventArgs e)
        {
            if (e.CurrentState == ConnectionState.Open)
                OpenConnection();
            else if (e.CurrentState == ConnectionState.Closed)
                CloseConnection();
            // 利用者が登録したハンドラーには、sender をこの接続にして通知する。
            OnStateChange(e);
        }

        private void OpenConnection()
        {
            string? dataSource = GetPropertyOrNull(_innerConnection, static connection => connection.DataSource);
            string? database = GetPropertyOrNull(_innerConnection, static connection => connection.Database);
            Guid connectionId = _info.Open(_openMethod, dataSource, database);
            // OnConnectionOpened で例外が発生しても接続は開いたままで、後の Close で接続数から外されるため、通知の前に数えておく。
            // 閾値に達したかは、数えた時点で判定する (通知の直前に判定すると、その間の他の接続の Open / Close で結果や対象の接続が変わるため)。
            bool tooMany = CountOpen(out int openCount, out int notificationGeneration);
            try
            {
                _traceHandler.OnConnectionOpened(_info);
            }
            catch
            {
                // 通知しないまま通知済みにならないよう取り消し、次に閾値以上で数えたときに通知されるようにする。
                if (tooMany)
                    _openConnectionCounter?.CancelNotification(notificationGeneration);
                throw;
            }
            finally
            {
                // OnConnectionOpened で例外が発生しても接続は開いたままのため、計測と長時間 Open の監視は開始する。
                // OnConnectionOpened の実行時間を接続時間に含めないよう、通知の後に開始する。
                // OnConnectionOpened の中で閉じられた場合は CloseConnection で停止済み、開き直された場合はその Open で開始済みのため、開始しない。
                if (_info.IsOpen && _info.ConnectionId == connectionId)
                {
                    _info.Start();
                    StartOpenWatch();
                }
            }
            if (tooMany)
                _traceHandler.OnTooManyOpenConnectionsDetected(_info, openCount);

            // DataSource や Database の取得で常に例外を投げるプロバイダーが存在する。
            // 診断用の値を取得できないだけで接続を失敗させないよう、例外は無視する。
            static string? GetPropertyOrNull(DbConnection connection, Func<DbConnection, string?> getProperty)
            {
                try
                {
                    return getProperty(connection);
                }
                catch
                {
                    return null;
                }
            }
        }

        private void CloseConnection()
        {
            StopOpenWatch();
            UncountOpen();
            _info.Close();
            _traceHandler.OnConnectionClosed(_info);
        }

        private void StartOpenWatch()
        {
            var threshold = _context.LongOpenConnectionThreshold;
            // TimeSpan.Zero の場合は長時間 Open の監視を行わない。
            if (threshold == TimeSpan.Zero)
                return;
            // Close が通知されずに再度 Open が通知された場合は、前回の監視を停止して置き換える。
            var watch = ThresholdWatch<ConnectionInfo>.Start(_traceHandler, _info, static (handler, info) => handler.OnLongOpenConnectionDetected(info), threshold, _context.TimerScheduler);
            Interlocked.Exchange(ref _openWatch, watch)?.Stop();
        }

        private void StopOpenWatch() => Interlocked.Exchange(ref _openWatch, null)?.Stop();

        // 閾値に達して通知が必要な場合は true を返す。
        private bool CountOpen(out int openCount, out int notificationGeneration)
        {
            openCount = 0;
            notificationGeneration = 0;
            // Close が通知されずに再度 Open が通知された場合は、二重に数えない。
            if (_openConnectionCounter is null || _isCountedAsOpen)
                return false;
            _isCountedAsOpen = true;
            return _openConnectionCounter.Increment(out openCount, out notificationGeneration);
        }

        private void UncountOpen()
        {
            if (!_isCountedAsOpen)
                return;
            _isCountedAsOpen = false;
            _openConnectionCounter?.Decrement();
        }

        // dispose check
        ~TracingConnection()
        {
            // 開いたまま回収された場合、 Dispose 漏れとして通知するため、長時間 Open の監視は停止する。
            StopOpenWatch();
            // 開いたまま回収された場合は Close が通知されないため、ここで接続数から外す。
            UncountOpen();
            DataAccessTraceHandler.NotifyDisposeLeak(_traceHandler, _info);
        }
    }
}
