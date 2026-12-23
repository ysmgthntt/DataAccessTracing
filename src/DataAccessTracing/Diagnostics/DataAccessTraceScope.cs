using DataAccessTracing.Internal;
using DataAccessTracing.Monitoring;

namespace DataAccessTracing.Diagnostics
{
#if REPEATED_QUERY_DETECTION
    /// <summary>
    /// Represents a unit of data access, such as a web request or a batch job.
    /// </summary>
    /// <remarks>
    /// Currently, a scope is used only as the range in which executions of the same query are counted.
    /// Use <see cref="Begin"/> to make a scope current for the enclosed code, including asynchronous code.
    /// When the start and end are separate events, use <see cref="Create"/> together with <see cref="Resolver"/>.
    /// </remarks>
    // 実験中
    internal sealed class DataAccessTraceScope : IDisposable
    {
        private DataAccessTraceScope(string? name, DataAccessTraceScope? parent)
        {
            Name = name;
            Parent = parent;
        }

        /// <summary>
        /// Gets the unique identifier of the scope.
        /// </summary>
        public Guid Id { get; } = Guid.NewGuid();

        /// <summary>
        /// Gets the name of the scope.
        /// </summary>
        public string? Name { get; }

        // Begin の時点で現在のスコープだったもの。Dispose で現在のスコープに戻す。
        internal DataAccessTraceScope? Parent { get; }

        // スコープ内で始めた処理 (Fire-and-forget など) は、破棄後も別のスレッドからこのスコープを参照するため volatile にする。
        private volatile bool _isDisposed;
        // 意図して公開していない。破棄済みでも Name と Id は正しく、ログの相関などにはそのまま使えるため、利用者が破棄済みかを判定して使い分ける場面がない。
        // Current が破棄済みのスコープを返すのは、破棄後も動いている処理 (Fire-and-forget など) を、外側のスコープや接続単位で数えないためである。
        // 破棄済みなら null を返すようにすると、ログの相関が途切れるうえ、 null のときは接続単位で数えるという Current の説明とも合わなくなる。
        // 必要になれば、後から公開しても互換性は壊れない。
        internal bool IsDisposed => _isDisposed;

        private RepeatedQueryCounter? _repeatedQueryCounter;

        // N+1 問題の検出が無効の場合は作成しないよう、最初に数えるときに作成する。
        // 並行して最初に数えた場合も同じカウンターを使うよう、先に設定されたものを使う。
        internal RepeatedQueryCounter RepeatedQueryCounter
        {
            get
            {
                if (_repeatedQueryCounter is { } counter)
                    return counter;
                counter = new();
                return Interlocked.CompareExchange(ref _repeatedQueryCounter, counter, null) ?? counter;
            }
        }

        /// <summary>
        /// Gets the current scope.
        /// </summary>
        /// <remarks>
        /// Returns the scope begun by <see cref="Begin"/> in the current flow, even if it has been disposed.
        /// If there is none, returns the result of <see cref="Resolver"/>, or <see langword="null"/> if <see cref="Resolver"/> is not set.
        /// While this property returns <see langword="null"/>, such as when a scope created by <see cref="Create"/> is not returned by <see cref="Resolver"/>,
        /// queries are counted per connection instead.
        /// </remarks>
        public static DataAccessTraceScope? Current
            => ScopeStorage.Current ?? Resolver?.Invoke();

        /// <summary>
        /// Gets or sets the function that returns the current scope when no scope has been begun by <see cref="Begin"/>.
        /// </summary>
        /// <remarks>
        /// Use this with <see cref="Create"/> when a scope cannot enclose the code,
        /// such as a scope stored in <c>HttpContext.Items</c> between <c>BeginRequest</c> and <c>EndRequest</c> in ASP.NET.
        /// The function should return <see langword="null"/> when there is no scope, because an exception it throws propagates to the executing command.
        /// </remarks>
        public static Func<DataAccessTraceScope?>? Resolver { get; set; }

        /// <summary>
        /// Begins a scope and makes it current until it is disposed.
        /// </summary>
        /// <param name="name">The name of the scope.</param>
        /// <returns>The begun scope. Dispose it to restore the previous current scope.</returns>
        /// <remarks>
        /// The scope flows to asynchronous code and tasks started within it, such as <c>using (DataAccessTraceScope.Begin(name)) await next(context);</c>.
        /// On .NET Framework 3.5, the scope is current only on the calling thread.
        /// When scopes are nested, queries are counted only in the innermost scope.
        /// </remarks>
        public static DataAccessTraceScope Begin(string? name = null)
        {
            var scope = new DataAccessTraceScope(name, ScopeStorage.Current);
            ScopeStorage.Current = scope;
            return scope;
        }

        /// <summary>
        /// Creates a scope without making it current.
        /// </summary>
        /// <param name="name">The name of the scope.</param>
        /// <returns>The created scope.</returns>
        /// <remarks>
        /// Use this method when the start and end of the scope are separate events, such as <c>BeginRequest</c> and <c>EndRequest</c> in ASP.NET,
        /// and return the scope from <see cref="Resolver"/>.
        /// </remarks>
        public static DataAccessTraceScope Create(string? name = null)
            => new(name, parent: null);

        /// <summary>
        /// Ends the scope and restores its parent as the current scope.
        /// </summary>
        /// <remarks>
        /// Executions by code that still runs in this scope after disposal, such as fire-and-forget operations,
        /// are no longer counted, either in this scope or per connection.
        /// </remarks>
        public void Dispose()
        {
            _isDisposed = true;

            // 破棄後は数えないため、通知前の値のキー (ハッシュ) を手放す。
            // スコープへの参照が残っていても (RepeatedQueryDetails.Scope の保存など)、キーのメモリを持ち続けないようにする。
            // 破棄の時点で実行中のクエリが、この後でキーを加えることはある。そのクエリで閾値に達すると、
            // 破棄後に値の組み合わせの数を少なく数えて通知するが、破棄の前に数え始めた実行に限られ、まれなため許容する。
            _repeatedQueryCounter?.ClearValueKeys();

            // 外側のスコープを先に破棄した場合や Create で作成したスコープでは、現在のスコープは別物のため変えない。
            if (ScopeStorage.Current != this)
                return;

            // 親が破棄済みでも飛ばさずに戻す。破棄後も流れている処理 (Fire-and-forget) が入れ子のスコープを終えたときに、
            // 外側や接続単位で数えられないよう、破棄済みの親 (= 数えない) を現在のスコープに残す。
            // 同じ流れで外側を先に破棄した場合も破棄済みの外側が残るが、数えない側に倒れるため許容する。
            ScopeStorage.Current = Parent;
        }
    }
#else
    // RepeatedQueryDetails.Scope と DataAccessTracingOptions の XML コメントから参照されるため、型だけ残す。
    internal sealed class DataAccessTraceScope
    {
    }
#endif
}
