using System.Data;
using System.Data.Common;
using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    // GetCallerMethod の確認と置換テストは既定の StackTraceExcludedNamespacePrefixes を前提とするため、
    // StackTraceExcludedNamespacePrefixesTest より先に終わるよう CallerMethodFixture の対象にする。
    public class DataAccessTraceTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
    {
        private static int s_privateProviderFactoryCreateCount;
        internal static TracingContext GlobalContext { get; } = new(new DefaultDataAccessTraceHandler(), false);

        private sealed class PrivateProviderFactory : DbProviderFactory
        {
            public static readonly PrivateProviderFactory Instance = new();

            private PrivateProviderFactory()
            {
                s_privateProviderFactoryCreateCount++;
            }
        }

        private sealed class EmptyTraceHandler : DataAccessTraceHandler { }

        private sealed class DiagnosticTraceHandler : DataAccessTraceHandler
        {
            [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0028")]
            public readonly List<string> Messages = new();

            protected internal override void OnDiagnosticMessage(string message) => Messages.Add(message);
        }

        [Fact]
        public void ReplaceDbProviderFactoriesWithTracingProviders_ShouldReplaceFactory()
        {
            // 設定前
            var tracingFactory = new TracingProviderFactory(new TestProviderFactory());
            Assert.False(tracingFactory.IsParameterValidationEnabled);
            var piTraceHandler = tracingFactory.GetType().GetProperty("TraceHandler", BindingFlags.NonPublic | BindingFlags.Instance)!;
            Assert.IsType<DefaultDataAccessTraceHandler>(piTraceHandler.GetValue(tracingFactory, null));
#if NET
#pragma warning disable CA2000
            var tracingDataSource = new TracingDataSource(new TestDataSource());
            Assert.False(tracingDataSource.IsParameterValidationEnabled);
            Assert.IsType<DefaultDataAccessTraceHandler>(tracingDataSource.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler"));
#endif

            // 1 回目の設定
            var customHandler1 = new EmptyTraceHandler();
            DataAccessTrace.SetDefaultTraceHandler(customHandler1);
            DataAccessTrace.IsParameterValidationEnabledDefault = true;
            Assert.Same(customHandler1, DataAccessTrace.DefaultOptions.TraceHandler);
            Assert.True(DataAccessTrace.DefaultOptions.IsParameterValidationEnabled);
            var optionsWithFirstHandler = new DataAccessTracingOptions();
            Assert.Same(customHandler1, optionsWithFirstHandler.TraceHandler);

            Assert.False(tracingFactory.IsParameterValidationEnabled);
            Assert.IsType<DefaultDataAccessTraceHandler>(piTraceHandler.GetValue(tracingFactory, null));
            tracingFactory = new TracingProviderFactory(new TestProviderFactory());
            Assert.True(tracingFactory.IsParameterValidationEnabled);
            Assert.Same(customHandler1, piTraceHandler.GetValue(tracingFactory, null));
#if NET
            Assert.False(tracingDataSource.IsParameterValidationEnabled);
            Assert.IsType<DefaultDataAccessTraceHandler>(tracingDataSource.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler"));
            tracingDataSource = new TracingDataSource(new TestDataSource());
            Assert.True(tracingDataSource.IsParameterValidationEnabled);
            Assert.Same(customHandler1, tracingDataSource.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler"));
            Assert.True(tracingDataSource.IsParameterValidationEnabled);
            using (var connection = tracingDataSource.CreateConnection())
            using (var command = tracingDataSource.CreateCommand("SELECT 1"))
            using (var batch = tracingDataSource.CreateBatch())
            {
                Assert.Same(customHandler1, connection.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler"));
                Assert.Same(customHandler1, command.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler"));
                Assert.Same(customHandler1, batch.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler"));
            }
#endif

            _ = new TracingProviderFactory(new TestProviderFactory());
            _ = TracingProviderFactory<TestProviderFactory>.Instance;

            // 2 回目の設定
            var customHandler2 = new DiagnosticTraceHandler();
            DataAccessTrace.SetDefaultTraceHandler(customHandler2);
            DataAccessTrace.IsParameterValidationEnabledDefault = true;
            Assert.Same(customHandler1, optionsWithFirstHandler.TraceHandler);
            var optionsWithSecondHandler = new DataAccessTracingOptions();
            Assert.Same(customHandler2, optionsWithSecondHandler.TraceHandler);
            var factoryWithFirstHandler = new TracingProviderFactory(new TestProviderFactory(), optionsWithFirstHandler);
            var factoryWithSecondHandler = new TracingProviderFactory(new TestProviderFactory(), optionsWithSecondHandler);
            Assert.Same(customHandler1, factoryWithFirstHandler.ContextStore.Current.TraceHandler);
            Assert.Same(customHandler2, factoryWithSecondHandler.ContextStore.Current.TraceHandler);
#if NET
            using (var firstInner = new TestDataSource())
            using (var firstSource = new TracingDataSource(firstInner, optionsWithFirstHandler))
                Assert.Same(customHandler1, firstSource.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler"));
            using (var secondInner = new TestDataSource())
            using (var secondSource = new TracingDataSource(secondInner, optionsWithSecondHandler))
                Assert.Same(customHandler2, secondSource.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler"));
#endif

            Assert.Same(customHandler1, piTraceHandler.GetValue(tracingFactory, null));
            tracingFactory = new TracingProviderFactory(new TestProviderFactory());
            Assert.True(tracingFactory.IsParameterValidationEnabled);
            Assert.Same(customHandler2, piTraceHandler.GetValue(tracingFactory, null));
            var customHandler3 = new EmptyTraceHandler();
            tracingFactory = new TracingProviderFactory(new TestProviderFactory(), customHandler3);
            Assert.Same(customHandler3, piTraceHandler.GetValue(tracingFactory, null));
#if NET
            Assert.Same(customHandler1, tracingDataSource.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler"));
            tracingDataSource = new TracingDataSource(new TestDataSource());
            Assert.True(tracingDataSource.IsParameterValidationEnabled);
            Assert.Same(customHandler2, tracingDataSource.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler"));
            tracingDataSource = new TracingDataSource(new TestDataSource(), customHandler3);
            Assert.Same(customHandler3, tracingDataSource.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler"));
#pragma warning restore CA2000
#endif

            // ReplaceDbProviderFactoriesWithTracingProviders の確認

#if NET
            DbProviderFactories.RegisterFactory("PrivateProviderFactory", typeof(PrivateProviderFactory).AssemblyQualifiedName!);
#endif
            var before = DbProviderFactories.GetFactoryClasses();
            Assert.Equal(0, s_privateProviderFactoryCreateCount);

            var defaultInstance = VerifyDefaultInstanceBeforeReplace();
            VerifyOptionsKeepValuesCopiedFromDefaultInstance();

            DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders();
            VerifyDefaultInstanceAfterReplace(defaultInstance);
#if NET
            Assert.Equal(1, s_privateProviderFactoryCreateCount);
#else
            Assert.Equal(0, s_privateProviderFactoryCreateCount);
#endif
            // DataAccessTrace のメンバーの例外メッセージには、DefaultOptions 側ではなく呼び出したメンバー名が使われる。
            Assert.Equal($"{nameof(DataAccessTrace.SetDefaultTraceHandler)} must be called before {nameof(DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders)}.",
                Assert.Throws<InvalidOperationException>(() => DataAccessTrace.SetDefaultTraceHandler(new EmptyTraceHandler())).Message);
            Assert.Equal($"{nameof(DataAccessTrace.IsParameterValidationEnabledDefault)} must be set before {nameof(DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders)}.",
                Assert.Throws<InvalidOperationException>(() => DataAccessTrace.IsParameterValidationEnabledDefault = true).Message);
            Assert.Throws<InvalidOperationException>(() => DataAccessTrace.DefaultOptions.TraceHandler = new EmptyTraceHandler());
            Assert.Throws<InvalidOperationException>(() => DataAccessTrace.DefaultOptions.IsParameterValidationEnabled = true);
            Assert.Throws<InvalidOperationException>(() => DataAccessTrace.DefaultOptions.ParameterBindingMode = ParameterBindingMode.Named);
            Assert.Throws<InvalidOperationException>(() => DataAccessTrace.DefaultOptions.SensitiveParameterNameKeywords = ["custom"]);
            Assert.Throws<InvalidOperationException>(() => DataAccessTrace.DefaultOptions.IsParameterInfoValueMaskingEnabled = true);
            Assert.Throws<InvalidOperationException>(() => DataAccessTrace.DefaultOptions.IsCallerMethodCaptureEnabled = true);
            var prefixes = DataAccessTrace.StackTraceExcludedNamespacePrefixes;
            Assert.Throws<InvalidOperationException>(() => DataAccessTrace.DefaultOptions.StackTraceExcludedNamespacePrefixes = ["custom"]);
            Assert.Equal($"{nameof(DataAccessTrace.StackTraceExcludedNamespacePrefixes)} must be set before {nameof(DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders)}.",
                Assert.Throws<InvalidOperationException>(() => DataAccessTrace.StackTraceExcludedNamespacePrefixes = ["custom"]).Message);
            Assert.Same(prefixes, DataAccessTrace.StackTraceExcludedNamespacePrefixes);
            // 個別のオプションは置換後も変更できる。
            var options = new DataAccessTracingOptions { StackTraceExcludedNamespacePrefixes = ["custom"] };
            Assert.Equal(new[] { "custom" }, options.StackTraceExcludedNamespacePrefixes);

            for (int i = 0; i < 3; i++)
            {
                var after = DbProviderFactories.GetFactoryClasses();
                Assert.Equal(before.Rows.Count, after.Rows.Count);
                foreach (DataRow row in before.Rows)
                {
                    var name = row["InvariantName"].ToString()!;
                    var factory = DbProviderFactories.GetFactory(name);
#pragma warning disable xUnit2032 // Type assertions based on 'assignable from' are confusingly named
                    tracingFactory = Assert.IsAssignableFrom<TracingProviderFactory>(factory);
#pragma warning restore xUnit2032 // Type assertions based on 'assignable from' are confusingly named
                    var typeName = row["AssemblyQualifiedName"].ToString()!;
                    Type originalType = Type.GetType(typeName)!;
                    Assert.Equal(originalType, tracingFactory.InnerFactory.GetType());
                    Assert.True(tracingFactory.IsParameterValidationEnabled);
                }
                Assert.Equal(1, s_privateProviderFactoryCreateCount);

#if NET
                DbProviderFactories.RegisterFactory($"TestProviderFactory{i}", TestProviderFactory.Instance);
                foreach (DataRow row in DbProviderFactories.GetFactoryClasses().Rows)
                {
                    if (!before.AsEnumerable().Any(r => r["InvariantName"].ToString() == row["InvariantName"].ToString()))
                    {
                        var newrow = before.NewRow();
                        newrow.ItemArray = row.ItemArray;
                        before.Rows.Add(newrow);
                        break;
                    }
                }
#endif

                DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders();
                Assert.Equal(1, s_privateProviderFactoryCreateCount);
#if NET
                Assert.Contains("DataAccessTracing: Already replaced - PrivateProviderFactory", customHandler2.Messages);
#else
                if (before.Rows.Count > 0)
                    Assert.Contains($"DataAccessTracing: Already replaced - {before.Rows[0]["Name"]}", customHandler2.Messages);
#endif
            }
        }

        // グローバルの DefaultOptions を変更すると並列実行中の他のテストに影響するため、別の既定値インスタンスで確認する。
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0300")]
        private static DataAccessTracingOptions VerifyDefaultInstanceBeforeReplace()
        {
            var defaults = DataAccessTracingOptions.CreateDefault();
            var keywords = new List<string> { "custom" };
            defaults.SensitiveParameterNameKeywords = keywords;
            keywords.Add("other");
            Assert.Equal(new[] { "custom" }, defaults.SensitiveParameterNameKeywords);
            var masking = defaults.GetSensitiveParameterMasking("options");
            Assert.Equal(new[] { "custom" }, masking.Keywords);
            Assert.False(masking.IsParameterInfoValueMaskingEnabled);
            Assert.Same(masking, defaults.GetSensitiveParameterMasking("options"));

            defaults.IsParameterInfoValueMaskingEnabled = true;
            masking = defaults.GetSensitiveParameterMasking("options");
            Assert.Equal(new[] { "custom" }, masking.Keywords);
            Assert.True(masking.IsParameterInfoValueMaskingEnabled);

            defaults.SensitiveParameterNameKeywords = null;
            Assert.Null(defaults.GetSensitiveParameterMasking("options").Keywords);

            var handler = new EmptyTraceHandler();
            defaults.TraceHandler = handler;
            defaults.IsParameterValidationEnabled = true;
            defaults.ParameterBindingMode = ParameterBindingMode.Positional;
            Assert.Same(handler, defaults.TraceHandler);
            Assert.True(defaults.IsParameterValidationEnabled);
            Assert.Equal(ParameterBindingMode.Positional, defaults.ParameterBindingMode);
            return defaults;
        }

        // new した時点の既定値がオプションにコピーされ、その後の既定値やオプションの変更がファクトリーに影響しないことを確認する。
        // 既定値インスタンスの setter は置き換え後に例外となるため、置き換え前に呼び出す。
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0300")]
        private static void VerifyOptionsKeepValuesCopiedFromDefaultInstance()
        {
            var defaults = DataAccessTracingOptions.CreateDefault();
            var firstHandler = new EmptyTraceHandler();
            defaults.TraceHandler = firstHandler;
            defaults.IsParameterValidationEnabled = true;
            defaults.ParameterBindingMode = ParameterBindingMode.Positional;
            defaults.SensitiveParameterNameKeywords = ["first"];
            defaults.IsParameterInfoValueMaskingEnabled = true;

            // ① new した時点の既定値をコピーする。
            var options = new DataAccessTracingOptions(defaults);

            // ② new した後に既定値を変更しても、作成済みのオプションには反映されない。
            defaults.TraceHandler = new EmptyTraceHandler();
            defaults.IsParameterValidationEnabled = false;
            defaults.ParameterBindingMode = ParameterBindingMode.OraclePositional;
            defaults.SensitiveParameterNameKeywords = ["second"];
            defaults.IsParameterInfoValueMaskingEnabled = false;

            Assert.Same(firstHandler, options.TraceHandler);
            Assert.True(options.IsParameterValidationEnabled);
            Assert.Equal(ParameterBindingMode.Positional, options.ParameterBindingMode);
            Assert.Equal(new[] { "first" }, options.SensitiveParameterNameKeywords);
            Assert.True(options.IsParameterInfoValueMaskingEnabled);

            // ③ オプションからファクトリーを作成すると ① の時点の値が使われる。
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            AssertFirstValues(factory.ContextStore.Current);

            // ④ ファクトリー作成後に既定値やオプションを変更しても、ファクトリーには影響しない。
            defaults.TraceHandler = new EmptyTraceHandler();
            defaults.IsParameterValidationEnabled = false;
            defaults.ParameterBindingMode = ParameterBindingMode.Named;
            defaults.SensitiveParameterNameKeywords = ["third"];
            defaults.IsParameterInfoValueMaskingEnabled = false;
            options.TraceHandler = new EmptyTraceHandler();
            options.IsParameterValidationEnabled = false;
            options.ParameterBindingMode = ParameterBindingMode.Named;
            options.SensitiveParameterNameKeywords = ["third"];
            options.IsParameterInfoValueMaskingEnabled = false;

            AssertFirstValues(factory.ContextStore.Current);
            using var connection = factory.CreateConnection()!;
            AssertFirstValues(connection.GetPrivateFieldValue<TracingContext>("_context")!);

            void AssertFirstValues(TracingContext context)
            {
                Assert.Same(firstHandler, context.TraceHandler);
                Assert.True(context.IsParameterValidationEnabled);
                Assert.Equal(ParameterBindingMode.Positional, context.ParameterBindingMode);
                var masking = context.SensitiveParameterMasking;
                Assert.Equal(new[] { "first" }, masking.Keywords);
                Assert.True(masking.IsParameterInfoValueMaskingEnabled);
                Assert.True(masking.IsSensitive("@FirstName"));
                Assert.False(masking.IsSensitive("@SecondName"));
                Assert.False(masking.IsSensitive("@ThirdName"));
            }
        }

        private static void VerifyDefaultInstanceAfterReplace(DataAccessTracingOptions defaults)
        {
            Assert.Contains("DefaultOptions.TraceHandler", Assert.Throws<InvalidOperationException>(() => defaults.TraceHandler = new EmptyTraceHandler()).Message);
            Assert.Contains("DefaultOptions.IsParameterValidationEnabled", Assert.Throws<InvalidOperationException>(() => defaults.IsParameterValidationEnabled = false).Message);
            Assert.Contains("DefaultOptions.ParameterBindingMode", Assert.Throws<InvalidOperationException>(() => defaults.ParameterBindingMode = ParameterBindingMode.Named).Message);
            Assert.Contains("DefaultOptions.SensitiveParameterNameKeywords", Assert.Throws<InvalidOperationException>(() => defaults.SensitiveParameterNameKeywords = ["custom"]).Message);
            Assert.Contains("DefaultOptions.IsParameterInfoValueMaskingEnabled", Assert.Throws<InvalidOperationException>(() => defaults.IsParameterInfoValueMaskingEnabled = false).Message);
            Assert.Equal(ParameterBindingMode.Positional, defaults.ParameterBindingMode);
            Assert.True(defaults.IsParameterInfoValueMaskingEnabled);

            Assert.Contains("DefaultOptions.IsCallerMethodCaptureEnabled", Assert.Throws<InvalidOperationException>(() => defaults.IsCallerMethodCaptureEnabled = false).Message);
            Assert.True(defaults.IsCallerMethodCaptureEnabled);

            // StackTraceExcludedNamespacePrefixes も置き換え後は変更できず、値も変わらない。
            var prefixes = defaults.StackTraceExcludedNamespacePrefixes;
            Assert.Contains("DefaultOptions.StackTraceExcludedNamespacePrefixes", Assert.Throws<InvalidOperationException>(() => defaults.StackTraceExcludedNamespacePrefixes = ["Custom."]).Message);
            Assert.Same(prefixes, defaults.StackTraceExcludedNamespacePrefixes);
            Assert.False(defaults.StackTraceExcludedNamespacePrefixesSpecified);
        }

#if NETFRAMEWORK
        [Fact]
        public void ReplaceProviderTableRows_SkipsUnresolvableRows()
        {
            // グローバルのプロバイダーテーブルを変更すると他のテストに影響するため、同じ形のテーブルで確認する。
            var table = new DataTable(nameof(DbProviderFactories));
            table.Columns.Add("Name", typeof(string));
            var colTypeName = table.Columns.Add("AssemblyQualifiedName", typeof(string));
            var validTypeName = typeof(TestProviderFactory).AssemblyQualifiedName!;
            var replacedTypeName = typeof(TracingProviderFactory<TestProviderFactory>).AssemblyQualifiedName!;
            const string notFoundTypeName = "No.Such.ProviderFactory, No.Such.Assembly";
            var notFactoryTypeName = typeof(string).AssemblyQualifiedName!;
            table.Rows.Add("Valid1", validTypeName);
            table.Rows.Add("NotFound", notFoundTypeName);
            table.Rows.Add("NotFactory", notFactoryTypeName);
            table.Rows.Add("Replaced", replacedTypeName);
            table.Rows.Add("Valid2", validTypeName);
            colTypeName.ReadOnly = true;

            var handler = new DiagnosticTraceHandler();
            DataAccessTrace.ReplaceProviderTableRows(table, handler);

            Assert.Equal(replacedTypeName, table.Rows[0][colTypeName]);
            Assert.Equal(notFoundTypeName, table.Rows[1][colTypeName]);
            Assert.Equal(notFactoryTypeName, table.Rows[2][colTypeName]);
            Assert.Equal(replacedTypeName, table.Rows[3][colTypeName]);
            Assert.Equal(replacedTypeName, table.Rows[4][colTypeName]);
            Assert.True(colTypeName.ReadOnly);

            Assert.Equal(3, handler.Messages.Count);
            Assert.Equal($"DataAccessTracing: Failed to get type for - NotFound Type not found: {notFoundTypeName}", handler.Messages[0]);
            Assert.True(handler.Messages[1].StartsWith("DataAccessTracing: Failed to create tracing provider type for - NotFactory ", StringComparison.Ordinal), handler.Messages[1]);
            Assert.Equal("DataAccessTracing: Already replaced - Replaced", handler.Messages[2]);
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE1006")]
        private sealed class ThrowingDiagnosticTraceHandler : DataAccessTraceHandler
        {
            internal readonly InvalidOperationException Exception = new("Diagnostic handler failed");
            internal int CallCount;

            protected internal override void OnDiagnosticMessage(string message)
            {
                CallCount++;
                throw Exception;
            }
        }

        [Fact]
        public void ReplaceProviderTableRows_PropagatesDiagnosticHandlerException()
        {
            var typeNames = new[]
            {
                "No.Such.ProviderFactory, No.Such.Assembly",
                typeof(string).AssemblyQualifiedName!,
                typeof(TracingProviderFactory<TestProviderFactory>).AssemblyQualifiedName!,
            };
            foreach (var typeName in typeNames)
            {
                var table = new DataTable(nameof(DbProviderFactories));
                table.Columns.Add("Name", typeof(string));
                var colTypeName = table.Columns.Add("AssemblyQualifiedName", typeof(string));
                table.Rows.Add("Provider", typeName);
                colTypeName.ReadOnly = true;
                var handler = new ThrowingDiagnosticTraceHandler();

                var exception = Assert.Throws<InvalidOperationException>(() => DataAccessTrace.ReplaceProviderTableRows(table, handler));

                Assert.Same(handler.Exception, exception);
                Assert.Equal(1, handler.CallCount);
                Assert.Equal(typeName, table.Rows[0][colTypeName]);
                Assert.True(colTypeName.ReadOnly);
            }
        }
#endif

        [Fact]
        public void SetDefaultTraceHandler_ThrowsArgumentNullException_WhenHandlerIsNull()
        {
            Assert.Throws<ArgumentNullException>("traceHandler", () => DataAccessTrace.SetDefaultTraceHandler(null!));
        }

        [Fact]
        public void GetCallerMethodTest()
        {
            Assert.Equal(nameof(GetCallerMethodTest), DataAccessTrace.GetCallerMethod(0, GlobalContext)?.Name);
#pragma warning disable IDE0039
            Func<string?> getCallerMethodNameFunc = () => DataAccessTrace.GetCallerMethod(0, GlobalContext)?.Name;
#pragma warning restore IDE0039
            Assert.Equal(nameof(GetCallerMethodTest), getCallerMethodNameFunc());
            static string? GetCallerMethodName()
                => DataAccessTrace.GetCallerMethod(0, GlobalContext)?.Name;
            Assert.True(GetCallerMethodName()?.Contains(nameof(GetCallerMethodTest)) ?? false);
            var programMainMethod = Program.GetCallerMethod();
            Assert.Equal("Program", programMainMethod?.DeclaringType?.Name);
            Assert.True(programMainMethod?.Name?.Contains('<') ?? false);
        }

        private static class Program
        {
            public static MethodBase? GetCallerMethod()
            {
                // Release ビルドでインライン化や末尾呼び出しの最適化によりフレームが消えないようにする。
                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
                static MethodBase? GetCallerMethodCore()
                    => DataAccessTrace.GetCallerMethod(0, GlobalContext);

                return GetCallerMethodCore();
            }
        }

        [Fact]
#if !NET35
        public async Task GetCallerMethodAsyncTest()
        {
            static async Task<MethodBase?> GetCallerMethodAsync()
                => DataAccessTrace.GetCallerMethod(0, GlobalContext);
            var method = await GetCallerMethodAsync();
            var declaringType = method?.DeclaringType;
            var fullName = declaringType?.FullName;
            Assert.True(fullName?.StartsWith("DataAccessTracing.Tests.DataAccessTraceTest") ?? false);
            Assert.True(fullName?.Contains(nameof(GetCallerMethodAsyncTest)) ?? false);
            Assert.True(fullName?.Contains('<') ?? false);
        }
#else
        public void GetCallerMethodAsyncTest() { }
#endif
    }
}
