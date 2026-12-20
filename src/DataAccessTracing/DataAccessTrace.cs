using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Internal;

namespace DataAccessTracing
{
    /// <summary>
    /// Provides global configuration and initialization methods for DataAccessTracing.
    /// </summary>
    public static class DataAccessTrace
    {
        private static bool s_replaced;

#if NETFRAMEWORK
        // ConfiguredTracingProviderFactory が DefaultOptions から TracingProviderFactory を作成したか。作成後の DefaultOptions の変更は反映されないため、置き換え後と同じく禁止する。
        // 凍結の理由を例外メッセージで区別するため、 s_replaced とは別に持つ (s_replaced は置き換え済みなら何もしない判定にも使う)。
        private static bool s_configuredFactoryCreated;

        internal static void MarkConfiguredFactoryCreated() => s_configuredFactoryCreated = true;
#endif

        /// <summary>
        /// Replaces all database provider factories registered in <see cref="System.Data.Common.DbProviderFactories"/>
        /// with tracing provider factories.
        /// </summary>
        /// <remarks>
        /// This method can be called multiple times to replace database provider factories
        /// registered since the previous call.
        /// On .NET Framework, this method does nothing when the <c>isDbProviderFactoriesReplacementEnabled</c> attribute
        /// of the <c>dataAccessTracing</c> section in the configuration file is <see langword="false"/>.
        /// </remarks>
        public static void ReplaceDbProviderFactoriesWithTracingProviders()
        {
#if NETFRAMEWORK
            // .NET Framework では DbProviderFactories.RegisterFactory がなく一覧は基本的に変化しないため、置き換え済みなら何もしない。
            if (s_replaced)
                return;

            // 一時的に無効にしたい場合に、コードを変えずに構成ファイルで切り替えられるようにする。
            // 置き換えていないため、プロバイダーテーブルが見つからない場合と同じく、置き換え済み (s_replaced) にはしない。
            if (!Configuration.DataAccessTracingSection.IsDbProviderFactoriesReplacementEnabledInConfiguration)
            {
                // 無効化した旨を構成済みの TraceHandler へ通知するため、あえて DefaultTraceHandler (DefaultOptions の作成を含む) を参照している。
                DefaultTraceHandler.OnDiagnosticMessage($"{nameof(DataAccessTracing)}: DbProviderFactories replacement is disabled in the configuration file.");
                return;
            }

            // Force Creation
            _ = DbProviderFactories.GetFactoryClasses();

            DataTable providerTable;
            // for .NET 4.x
            var fi = typeof(DbProviderFactories).GetField("_providerTable", BindingFlags.NonPublic | BindingFlags.Static);
            if (fi is not null)
            {
                providerTable = (DataTable)fi.GetValue(null);
            }
            else
            {
                // for .NET 2.x, 3.x
                fi = typeof(DbProviderFactories).GetField("_configTable", BindingFlags.NonPublic | BindingFlags.Static);
                if (fi is not null)
                {
                    providerTable = ((DataSet)fi.GetValue(null)).Tables[nameof(DbProviderFactories)];
                }
                else
                {
                    DefaultTraceHandler.OnDiagnosticMessage($"{nameof(DataAccessTracing)}: Provider table not found.");
                    return;
                }
            }

            ReplaceProviderTableRows(providerTable, DefaultTraceHandler);
#else
            // DbProviderFactories.RegisterFactory で追加できるので、何度でも実行できるように s_replaced はチェックしない。
            // DbProviderFactories.RegisterFactory は Type を渡すとインスタンス化される。
            // すでにインスタンス化されている可能性が高いため、そのまま取得して処理する。
            foreach (var providerName in DbProviderFactories.GetProviderInvariantNames())
            {
                if (!DbProviderFactories.TryGetFactory(providerName, out var factory))
                    continue;

                if (factory is TracingProviderFactory)
                {
                    DefaultTraceHandler.OnDiagnosticMessage($"{nameof(DataAccessTracing)}: Already replaced - {providerName}");
                    continue;
                }

                var tracingFactory = new TracingProviderFactory(factory);

                DbProviderFactories.UnregisterFactory(providerName);
                DbProviderFactories.RegisterFactory(providerName, tracingFactory);
            }
#endif

            s_replaced = true;
        }

#if NETFRAMEWORK
        // テストでグローバルのプロバイダーテーブルを変更せずに確認できるよう、テーブルとハンドラーを引数で受け取る。
        internal static void ReplaceProviderTableRows(DataTable providerTable, DataAccessTraceHandler traceHandler)
        {
            var colTypeName = providerTable.Columns[nameof(Type.AssemblyQualifiedName)];
            colTypeName.ReadOnly = false;
            try
            {
                var thisAssembly = typeof(DataAccessTrace).Assembly;
                foreach (DataRow row in providerTable.Rows)
                {
                    string factoryTypeName = (string)row[colTypeName];

                    // machine.config に登録されているがアセンブリがインストールされていないプロバイダーなどがあり得るため、
                    // 1 つのプロバイダーで失敗しても他のプロバイダーの置換は続ける。
                    // OnDiagnosticMessage で発生した例外を catch しないよう、 try にはリフレクションの呼び出しのみを含める。
                    Type? factoryType;
                    try
                    {
                        // 型が見つからない場合は例外ではなく null が返る。
                        factoryType = Type.GetType(factoryTypeName);
                    }
                    catch (Exception ex)
                    {
                        traceHandler.OnDiagnosticMessage($"{nameof(DataAccessTracing)}: Failed to get type for - {row["Name"]} {ex.Message}");
                        continue;
                    }

                    if (factoryType is null)
                    {
                        traceHandler.OnDiagnosticMessage($"{nameof(DataAccessTracing)}: Failed to get type for - {row["Name"]} Type not found: {factoryTypeName}");
                        continue;
                    }

                    // このライブラリの型 (TracingProviderFactory<T> や ConfiguredTracingProviderFactory) はトレース用のファクトリーのため、置き換え済みとして扱う。
                    // 名前空間の前方一致では、利用者の DataAccessTracing.Xxx などの型まで対象になるため、アセンブリで判定する。
                    if (factoryType.Assembly == thisAssembly)
                    {
                        traceHandler.OnDiagnosticMessage($"{nameof(DataAccessTracing)}: Already replaced - {row["Name"]}");
                        continue;
                    }

                    Type proxyType;
                    try
                    {
                        // DbProviderFactory の派生クラスでない場合は ArgumentException が発生する。
                        proxyType = typeof(TracingProviderFactory<>).MakeGenericType(factoryType);
                    }
                    catch (Exception ex)
                    {
                        traceHandler.OnDiagnosticMessage($"{nameof(DataAccessTracing)}: Failed to create tracing provider type for - {row["Name"]} {ex.Message}");
                        continue;
                    }

                    row[colTypeName] = proxyType.AssemblyQualifiedName;
                }
            }
            finally
            {
                colTypeName.ReadOnly = true;
            }
        }
#endif

        /// <summary>
        /// Gets the default tracing settings.
        /// </summary>
        /// <remarks>
        /// These values are used when no options are supplied and are copied by new <see cref="DataAccessTracingOptions"/>.
        /// Settings must be changed before calling <see cref="ReplaceDbProviderFactoriesWithTracingProviders"/>, and on .NET Framework, before <c>ConfiguredTracingProviderFactory</c> is first used.
        /// On .NET Framework, the initial values can be specified in the <c>dataAccessTracing</c> section of the configuration file;
        /// if the section is invalid, every access throws the configuration exception.
        /// </remarks>
#if !NETFRAMEWORK
        public static DataAccessTracingOptions DefaultOptions { get; } = DataAccessTracingOptions.CreateDefault();
#else
        public static DataAccessTracingOptions DefaultOptions
        {
            get
            {
                // 構成ファイルの誤りで型の初期化に失敗すると DataAccessTrace 全体が使えなくなるため、初回のアクセスで作成する。
                // 作成に失敗した場合は保持せず、アクセスのたびに原因の例外を投げる。
                if (s_defaultOptions is { } created)
                    return created;

                lock (s_defaultOptionsLock)
                {
                    // ロックを待っている間に、別のスレッドが作成を終えている場合がある。
                    if (s_defaultOptions is { } createdByOtherThread)
                        return createdByOtherThread;

                    // 作成中の再入を許すと、作成が再帰してスタックオーバーフロー (プロセスの終了) になる。
                    if (s_creatingDefaultOptions)
                        throw new InvalidOperationException($"{nameof(DataAccessTrace)}.{nameof(DefaultOptions)} cannot be accessed while it is being created, such as from the constructor of the configured trace handler.");

                    s_creatingDefaultOptions = true;
                    try
                    {
                        var options = DataAccessTracingOptions.CreateDefault();
                        Configuration.DataAccessTracingSection.ApplyConfiguration(options);
                        s_defaultOptions = options;
                        return options;
                    }
                    finally
                    {
                        s_creatingDefaultOptions = false;
                    }
                }
            }
        }

        // DefaultOptions のバッキングフィールド。
        // ロックの外で読み取るため、作成済みのインスタンスが他のスレッドから確実に見えるよう volatile にする
        // (field キーワードには volatile を付けられないため、フィールドを宣言する)。
        private static volatile DataAccessTracingOptions? s_defaultOptions;

        // DefaultOptions の作成を 1 回に限るためのロック。
        // 構成で指定されたハンドラーのコンストラクターは副作用を持ち得るため、同時にアクセスされても複数作成しない。
        // また、先に作成を終えたスレッドの後で置き換えが行われると、作成中の別のスレッドの設定が凍結チェックで失敗するため、作成中は待たせる。
        private static readonly object s_defaultOptionsLock = new();

        // DefaultOptions を作成中か。lock は同じスレッドから再入できるため、作成中の再入 (ハンドラーのコンストラクターからの参照など) を検出する。
        private static bool s_creatingDefaultOptions;
#endif

        // メッセージには利用者が呼び出したメンバー名を使う。メソッドの場合は verb に "called" を指定する。
        internal static void ThrowIfDefaultOptionsFrozen(string name, string verb = "set")
        {
            if (s_replaced)
                throw new InvalidOperationException($"{name} must be {verb} before {nameof(ReplaceDbProviderFactoriesWithTracingProviders)}.");
#if NETFRAMEWORK
            if (s_configuredFactoryCreated)
                throw new InvalidOperationException($"{name} must be {verb} before {nameof(ConfiguredTracingProviderFactory)} is first used, such as by {nameof(DbProviderFactories)}.{nameof(DbProviderFactories.GetFactory)}.");
#endif
        }

        internal static DataAccessTraceHandler DefaultTraceHandler => DefaultOptions.TraceHandler;

        /// <summary>
        /// Sets the default trace handler.
        /// </summary>
        /// <param name="traceHandler">The trace handler to use by default.</param>
        /// <remarks>
        /// This method must be called before
        /// <see cref="ReplaceDbProviderFactoriesWithTracingProviders"/>, and on .NET Framework, before <c>ConfiguredTracingProviderFactory</c> is first used.
        /// </remarks>
        /// <exception cref="System.InvalidOperationException">
        /// The method is called after <see cref="ReplaceDbProviderFactoriesWithTracingProviders"/> has been called,
        /// or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.
        /// </exception>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void SetDefaultTraceHandler(DataAccessTraceHandler traceHandler)
        {
            ArgumentNullException.ThrowIfNull(traceHandler);
            ThrowIfDefaultOptionsFrozen(nameof(SetDefaultTraceHandler), "called");
            DefaultOptions.TraceHandler = traceHandler;
        }

        /// <summary>
        /// Gets or sets a value indicating whether parameter validation is enabled by default.
        /// </summary>
        /// <remarks>
        /// This is equivalent to <see cref="DataAccessTracingOptions.IsParameterValidationEnabled"/> of <see cref="DefaultOptions"/>.
        /// This property must be set before calling
        /// <see cref="ReplaceDbProviderFactoriesWithTracingProviders"/>, and on .NET Framework, before <c>ConfiguredTracingProviderFactory</c> is first used.
        /// </remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static bool IsParameterValidationEnabledDefault
        {
            get => DefaultOptions.IsParameterValidationEnabled;
            set
            {
                ThrowIfDefaultOptionsFrozen(nameof(IsParameterValidationEnabledDefault));
                DefaultOptions.IsParameterValidationEnabled = value;
            }
        }

        /// <summary>
        /// Gets or sets the namespace prefixes to exclude when determining the caller's method from a stack trace.
        /// </summary>
        /// <remarks>
        /// This is equivalent to <see cref="DataAccessTracingOptions.StackTraceExcludedNamespacePrefixes"/> of <see cref="DefaultOptions"/>.
        /// Types whose full names start with one of the specified prefixes are excluded (ordinal, case-sensitive).
        /// An empty collection excludes no prefixes. The value is validated and copied when set.
        /// This property must be set before calling <see cref="ReplaceDbProviderFactoriesWithTracingProviders"/>, and on .NET Framework, before <c>ConfiguredTracingProviderFactory</c> is first used.
        /// </remarks>
        /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">The value contains a <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">
        /// The property is set after <see cref="ReplaceDbProviderFactoriesWithTracingProviders"/> has been called,
        /// or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.
        /// </exception>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static IEnumerable<string> StackTraceExcludedNamespacePrefixes
        {
            get => DefaultOptions.StackTraceExcludedNamespacePrefixes;
            set
            {
                ThrowIfDefaultOptionsFrozen(nameof(StackTraceExcludedNamespacePrefixes));
                DefaultOptions.StackTraceExcludedNamespacePrefixes = value;
            }
        }

#if REPEATED_QUERY_DETECTION
        /// <summary>
        /// Begins a scope and makes it current until it is disposed.
        /// </summary>
        /// <param name="name">The name of the scope.</param>
        /// <returns>The begun scope. Dispose it to restore the previous current scope.</returns>
        /// <remarks>
        /// The scope flows to asynchronous code and tasks started within it, such as <c>using (DataAccessTrace.BeginScope(name)) await next(context);</c>.
        /// On .NET Framework 3.5, the scope is current only on the calling thread.
        /// </remarks>
        // 実験中
        internal static DataAccessTraceScope BeginScope(string? name = null)
        {
            var scope = new DataAccessTraceScope(name, ScopeStorage.Current);
            ScopeStorage.Current = scope;
            return scope;
        }
#endif
    }
}
