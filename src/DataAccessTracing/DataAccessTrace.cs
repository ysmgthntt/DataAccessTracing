using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    /// <summary>
    /// Provides global configuration and initialization methods for DataAccessTracing.
    /// </summary>
    public static class DataAccessTrace
    {
        private static bool s_replaced;

        /// <summary>
        /// Replaces all database provider factories registered in <see cref="System.Data.Common.DbProviderFactories"/>
        /// with tracing provider factories.
        /// </summary>
        /// <remarks>
        /// This method can be called multiple times to replace database provider factories
        /// registered since the previous call.
        /// </remarks>
        public static void ReplaceDbProviderFactoriesWithTracingProviders()
        {
            // DbProviderFactories.RegisterFactory で追加できるので、 何度でも実行できるように _replaced はチェックしない。

#if NETFRAMEWORK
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
                foreach (DataRow row in providerTable.Rows)
                {
                    string factoryTypeName = (string)row[colTypeName];
                    if (factoryTypeName.StartsWith("DataAccessTracing.TracingProviderFactory", StringComparison.Ordinal))
                    {
                        traceHandler.OnDiagnosticMessage($"{nameof(DataAccessTracing)}: Already replaced - {row["Name"]}");
                        continue;
                    }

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
        /// Settings must be changed before calling <see cref="ReplaceDbProviderFactoriesWithTracingProviders"/>.
        /// </remarks>
        public static DataAccessTracingOptions DefaultOptions { get; } = DataAccessTracingOptions.CreateDefault();

        internal static void ThrowIfReplaced(string name)
        {
            if (s_replaced)
                throw new InvalidOperationException($"{name} must be set before {nameof(ReplaceDbProviderFactoriesWithTracingProviders)}.");
        }

        internal static DataAccessTraceHandler DefaultTraceHandler => DefaultOptions.TraceHandler;

        /// <summary>
        /// Sets the default trace handler.
        /// </summary>
        /// <param name="traceHandler">The trace handler to use by default.</param>
        /// <remarks>
        /// This method must be called before
        /// <see cref="ReplaceDbProviderFactoriesWithTracingProviders"/>.
        /// </remarks>
        /// <exception cref="System.InvalidOperationException">
        /// The method is called after <see cref="ReplaceDbProviderFactoriesWithTracingProviders"/> has been called.
        /// </exception>
        public static void SetDefaultTraceHandler(DataAccessTraceHandler traceHandler)
        {
            ArgumentNullException.ThrowIfNull(traceHandler);
            if (s_replaced)
                throw new InvalidOperationException($"{nameof(SetDefaultTraceHandler)} must be called before {nameof(ReplaceDbProviderFactoriesWithTracingProviders)}.");
            DefaultOptions.TraceHandler = traceHandler;
        }

        /// <summary>
        /// Gets or sets a value indicating whether parameter validation is enabled by default.
        /// </summary>
        /// <remarks>
        /// This is equivalent to <see cref="DataAccessTracingOptions.IsParameterValidationEnabled"/> of <see cref="DefaultOptions"/>.
        /// This property must be set before calling
        /// <see cref="ReplaceDbProviderFactoriesWithTracingProviders"/>.
        /// </remarks>
        public static bool IsParameterValidationEnabledDefault
        {
            get => DefaultOptions.IsParameterValidationEnabled;
            set
            {
                if (s_replaced)
                    throw new InvalidOperationException($"{nameof(IsParameterValidationEnabledDefault)} must be set before {nameof(ReplaceDbProviderFactoriesWithTracingProviders)}.");
                DefaultOptions.IsParameterValidationEnabled = value;
            }
        }

        /// <summary>
        /// Gets or sets the namespace prefixes to exclude when determining the caller's method from a stack trace.
        /// </summary>
        /// <remarks>
        /// This is equivalent to <see cref="DataAccessTracingOptions.StackTraceExcludedNamespacePrefixes"/> of <see cref="DefaultOptions"/>.
        /// Types whose full names start with one of the specified prefixes are excluded (ordinal, case-sensitive).
        /// If this property is <see langword="null"/>, no namespace prefixes are excluded. The value is validated and copied when set.
        /// This property must be set before calling <see cref="ReplaceDbProviderFactoriesWithTracingProviders"/>.
        /// </remarks>
        /// <exception cref="ArgumentException">The value contains a <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">The property is set after <see cref="ReplaceDbProviderFactoriesWithTracingProviders"/> has been called.</exception>
        public static IEnumerable<string>? StackTraceExcludedNamespacePrefixes
        {
            get => DefaultOptions.StackTraceExcludedNamespacePrefixes;
            set
            {
                if (s_replaced)
                    throw new InvalidOperationException($"{nameof(StackTraceExcludedNamespacePrefixes)} must be set before {nameof(ReplaceDbProviderFactoriesWithTracingProviders)}.");
                DefaultOptions.StackTraceExcludedNamespacePrefixes = value;
            }
        }

        // for Test
        // 置換後は DefaultOptions を変更できないため、テストで一時的に置換前の状態に戻せるようにする。
        internal static bool IsReplaced
        {
            get => s_replaced;
            set => s_replaced = value;
        }

        // startFrameCount にはフレーム 0 (このメソッド) と フレーム 1 (呼び出し元。必ずこのアセンブリ内) を飛ばす 2 を指定する。
        // 呼び出し元がインライン化されてフレーム数が変わっても、このアセンブリのフレームはループ内で読み飛ばされるため、
        // 2 であれば利用者のフレームを飛ばしてしまうことはない。
        // このメソッド自体がインライン化されるとフレーム 0 が呼び出し元になってしまうため、 NoInlining で保証する。
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static MethodBase? GetCallerMethod(int startFrameCount, TracingContext context)
        {
            if (!context.IsCallerMethodCaptureEnabled)
                return null;

            var useDefaultPrefixes = context.UseDefaultStackTracePrefixes;
            var excludedPrefixes = context.StackTraceExcludedNamespacePrefixes;

            var thisAssembly = typeof(DataAccessTrace).Assembly;
            var trace = new StackTrace();
            for (int index = startFrameCount; index < trace.FrameCount; index++)
            {
                var method = trace.GetFrame(index)?.GetMethod();
                if (method is null or { DeclaringType: null })
                    continue;
                var declaringType = method.DeclaringType;
                if (declaringType.Assembly == thisAssembly)
                    continue;
                var typeName = declaringType.FullName;
                // lambda method, anonymous type method, etc. are skipped.
                if (typeName is null || declaringType.Name.StartsWith("<>", StringComparison.Ordinal))
                    continue;
                if (useDefaultPrefixes)
                {
                    if (!typeName.StartsWith("System.", StringComparison.Ordinal) &&
                        !typeName.StartsWith("Microsoft.", StringComparison.Ordinal))
                    {
                        return method;
                    }
                }
                else
                {
                    bool exclude = false;
                    if (excludedPrefixes is not null)
                    {
                        foreach (var excludePrefix in excludedPrefixes)
                        {
                            if (typeName.StartsWith(excludePrefix, StringComparison.Ordinal))
                            {
                                exclude = true;
                                break;
                            }
                        }
                    }
                    if (!exclude)
                        return method;
                }
            }
            return null;
        }
    }
}
