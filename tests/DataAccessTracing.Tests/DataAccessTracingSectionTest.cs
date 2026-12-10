#if NETFRAMEWORK
using System.Configuration;
using DataAccessTracing.Configuration;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class DataAccessTracingSectionTest
    {
        private sealed class ConfiguredTraceHandler : DataAccessTraceHandler { }

        private sealed class TraceHandlerWithoutDefaultConstructor(int value) : DataAccessTraceHandler
        {
            public int Value => value;
        }

        private static string CreateConfig(string sectionXml) => $"""
            <?xml version="1.0" encoding="utf-8" ?>
            <configuration>
              <configSections>
                <section name="dataAccessTracing" type="DataAccessTracing.Configuration.DataAccessTracingSection, DataAccessTracing" />
              </configSections>
              {sectionXml}
            </configuration>
            """;

        // 構成ファイルのセクションを読み込み、結果を取得する。
        private static T LoadSection<T>(string sectionXml, Func<DataAccessTracingSection, T> read)
            => TestHelper.UseTemporaryConfigFile(CreateConfig(sectionXml), configPath =>
            {
                var fileMap = new ExeConfigurationFileMap { ExeConfigFilename = configPath };
                var config = ConfigurationManager.OpenMappedExeConfiguration(fileMap, ConfigurationUserLevel.None);
                return read((DataAccessTracingSection)config.GetSection("dataAccessTracing"));
            });

        // 構成ファイルのセクションを読み込み、初期値のオプションに反映して返す。
        // DefaultOptions と同じ初期値のインスタンスは置き換え後に変更できず、並列実行中の置き換えテストの影響を受けるため、コピーに反映する。
        private static DataAccessTracingOptions ApplySection(string sectionXml)
            => LoadSection(sectionXml, section =>
            {
                var options = new DataAccessTracingOptions(DataAccessTracingOptions.CreateDefault());
                section.ApplyTo(options);
                return options;
            });

        [Fact]
        public void IsDbProviderFactoriesReplacementEnabled_IsTrueUnlessDisabled()
        {
            Assert.True(LoadSection("<dataAccessTracing />", section => section.IsDbProviderFactoriesReplacementEnabled));
            Assert.True(LoadSection("""<dataAccessTracing isDbProviderFactoriesReplacementEnabled="true" />""", section => section.IsDbProviderFactoriesReplacementEnabled));
            Assert.False(LoadSection("""<dataAccessTracing isDbProviderFactoriesReplacementEnabled="false" />""", section => section.IsDbProviderFactoriesReplacementEnabled));
        }

        [Fact]
        public void ApplyTo_SetsSpecifiedValues()
        {
            var options = ApplySection($"""
                <dataAccessTracing
                    traceHandler="{typeof(ConfiguredTraceHandler).AssemblyQualifiedName}"
                    isParameterValidationEnabled="true"
                    parameterBindingMode="OraclePositional"
                    sensitiveParameterNameKeywords="secret,pin"
                    isParameterInfoValueMaskingEnabled="true"
                    isCallerMethodCaptureEnabled="false"
                    stackTraceExcludedNamespacePrefixes="System.,MyCompany.Data."
                    isAsyncCallerMethodResolutionEnabled="true"
                    longOpenConnectionThreshold="00:00:30"
                    longRunningTransactionThreshold="00:01:00"
                    openConnectionCountThreshold="50" />
                """);

            Assert.IsType<ConfiguredTraceHandler>(options.TraceHandler);
            Assert.True(options.IsParameterValidationEnabled);
            Assert.Equal(ParameterBindingMode.OraclePositional, options.ParameterBindingMode);
            Assert.Equal(new[] { "secret", "pin" }, options.SensitiveParameterNameKeywords);
            Assert.True(options.IsParameterInfoValueMaskingEnabled);
            Assert.False(options.IsCallerMethodCaptureEnabled);
            Assert.Equal(new[] { "System.", "MyCompany.Data." }, options.StackTraceExcludedNamespacePrefixes);
            Assert.True(options.IsAsyncCallerMethodResolutionEnabled);
            Assert.Equal(TimeSpan.FromSeconds(30), options.LongOpenConnectionThreshold);
            Assert.Equal(TimeSpan.FromMinutes(1), options.LongRunningTransactionThreshold);
            Assert.Equal(50, options.OpenConnectionCountThreshold);
        }

        [Fact]
        public void ApplyTo_KeepsInitialValues_WhenNotSpecified()
        {
            var initial = DataAccessTracingOptions.CreateDefault();

            var options = ApplySection("""<dataAccessTracing openConnectionCountThreshold="10" />""");

            Assert.IsType<DefaultDataAccessTraceHandler>(options.TraceHandler);
            Assert.False(options.IsParameterValidationEnabled);
            Assert.Equal(ParameterBindingMode.Named, options.ParameterBindingMode);
            Assert.Equal(initial.SensitiveParameterNameKeywords, options.SensitiveParameterNameKeywords);
            Assert.False(options.IsParameterInfoValueMaskingEnabled);
            Assert.True(options.IsCallerMethodCaptureEnabled);
            Assert.Equal(initial.StackTraceExcludedNamespacePrefixes, options.StackTraceExcludedNamespacePrefixes);
            Assert.False(options.IsAsyncCallerMethodResolutionEnabled);
            Assert.Equal(TimeSpan.Zero, options.LongOpenConnectionThreshold);
            Assert.Equal(TimeSpan.Zero, options.LongRunningTransactionThreshold);
            Assert.Equal(10, options.OpenConnectionCountThreshold);
        }

        [Fact]
        public void ApplyTo_SplitsListsAndRemovesEmptyItems()
        {
            var options = ApplySection("""
                <dataAccessTracing sensitiveParameterNameKeywords=" secret , pin ,, " stackTraceExcludedNamespacePrefixes="" />
                """);

            Assert.Equal(new[] { "secret", "pin" }, options.SensitiveParameterNameKeywords);
            Assert.Empty(options.StackTraceExcludedNamespacePrefixes);
        }

        [Fact]
        public void ApplyTo_ThrowsWithLocation_WhenValueIsOutOfRange()
        {
            var exception = Assert.Throws<ConfigurationErrorsException>(() => ApplySection("""
                <dataAccessTracing longOpenConnectionThreshold="-00:00:01" />
                """));

            Assert.Contains("'longOpenConnectionThreshold'", exception.Message);
            Assert.IsType<ArgumentOutOfRangeException>(exception.InnerException);
            // CreateConfig の 6 行目にセクションがある。
            Assert.Equal(6, exception.Line);
        }

        [Fact]
        public void ApplyTo_Throws_WhenTraceHandlerCannotBeCreated()
        {
            var exception = Assert.Throws<ConfigurationErrorsException>(() => ApplySection($"""
                <dataAccessTracing traceHandler="{typeof(TraceHandlerWithoutDefaultConstructor).AssemblyQualifiedName}" />
                """));

            Assert.Contains("'traceHandler'", exception.Message);
            Assert.IsType<MissingMethodException>(exception.InnerException);
        }

        [Fact]
        public void Load_Throws_WhenAttributeIsInvalid()
        {
            // 型や値の誤り、属性名の誤りは、構成の読み込みで例外になる。
            var sections = new[]
            {
                $"""<dataAccessTracing traceHandler="{typeof(string).AssemblyQualifiedName}" />""",
                """<dataAccessTracing traceHandler="No.Such.TraceHandler, No.Such.Assembly" />""",
                """<dataAccessTracing parameterBindingMode="Unknown" />""",
                """<dataAccessTracing isParameterValidationEnabled="yes" />""",
                """<dataAccessTracing isParameterValidationEnable="true" />""",
            };
            foreach (var section in sections)
                Assert.Throws<ConfigurationErrorsException>(() => ApplySection(section));
        }

        // ---- DefaultOptions への反映 ----
        // DefaultOptions は一度作成するとやり直せないため、構成ファイルを指定した別の AppDomain で実行する。

        [Fact]
        public void DefaultOptions_UsesConfiguration()
        {
            var result = TestHelper.RunInDomain(CreateConfig("""
                <dataAccessTracing isParameterValidationEnabled="true" openConnectionCountThreshold="10" />
                """), static () =>
            {
                var defaults = DataAccessTrace.DefaultOptions;
                var factory = new TracingProviderFactory(new TestProviderFactory());
                AppDomain.CurrentDomain.SetData(TestHelper.DomainResultKey, string.Join(",", new[]
                {
                    defaults.IsParameterValidationEnabled.ToString(),
                    defaults.OpenConnectionCountThreshold.ToString(),
                    new DataAccessTracingOptions().OpenConnectionCountThreshold.ToString(),
                    factory.IsParameterValidationEnabled.ToString(),
                    // 構成ファイルの値は初期値で、置き換えの前ならコードで変更できる。
                    (DataAccessTrace.IsParameterValidationEnabledDefault = false).ToString(),
                }));
            });

            Assert.Equal("True,10,10,True,False", result);
        }

        [Fact]
        public void DefaultOptions_ThrowsOnEveryAccess_WhenConfigurationIsInvalid()
        {
            var result = TestHelper.RunInDomain(CreateConfig("""
                <dataAccessTracing longOpenConnectionThreshold="-00:00:01" />
                """), static () =>
            {
                // 型の初期化の失敗 (TypeInitializationException) にはならず、アクセスのたびに構成の例外になる。
                AppDomain.CurrentDomain.SetData(TestHelper.DomainResultKey, DescribeException() + "\n" + DescribeException());

                static string DescribeException()
                {
                    try
                    {
                        return "No exception: " + DataAccessTrace.DefaultOptions;
                    }
                    catch (Exception ex)
                    {
                        return ex.GetType().Name + " -> " + ex.InnerException?.GetType().Name;
                    }
                }
            });

            Assert.Equal("ConfigurationErrorsException -> ArgumentOutOfRangeException\nConfigurationErrorsException -> ArgumentOutOfRangeException", result);
        }

        // コンストラクターで DefaultOptions を参照する (new DataAccessTracingOptions() は DefaultOptions の値をコピーする) ハンドラー。
        private sealed class ReentrantTraceHandler : DataAccessTraceHandler
        {
            public ReentrantTraceHandler() => _ = new DataAccessTracingOptions();
        }

        [Fact]
        public void DefaultOptions_Throws_WhenTraceHandlerAccessesDefaultOptionsWhileCreating()
        {
            var result = TestHelper.RunInDomain(CreateConfig($"""
                <dataAccessTracing traceHandler="{typeof(ReentrantTraceHandler).AssemblyQualifiedName}" />
                """), static () =>
            {
                // 作成が再帰してスタックオーバーフロー (プロセスの終了) にならず、原因の分かる例外になる。
                string result;
                try
                {
                    result = "No exception: " + DataAccessTrace.DefaultOptions;
                }
                catch (Exception ex)
                {
                    result = ex.GetType().Name + " -> " + ex.InnerException?.GetType().Name + ": " + ex.InnerException?.Message;
                }
                AppDomain.CurrentDomain.SetData(TestHelper.DomainResultKey, result);
            });

            Assert.Equal("ConfigurationErrorsException -> InvalidOperationException: "
                + "DataAccessTrace.DefaultOptions cannot be accessed while it is being created, such as from the constructor of the configured trace handler.", result);
        }

        // 作成中に別のスレッドが DefaultOptions にアクセスするよう、作成を遅らせるハンドラー。
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE1006")]
        private sealed class SlowTraceHandler : DataAccessTraceHandler
        {
            internal static int CreateCount;
            internal static readonly ManualResetEvent Creating = new(false);
            internal static readonly ManualResetEvent OtherThreadAccessing = new(false);

            public SlowTraceHandler()
            {
                Interlocked.Increment(ref CreateCount);
                Creating.Set();
                OtherThreadAccessing.WaitOne(5000);
                // 別のスレッドが DefaultOptions の取得を始めるまでの時間を空ける。
                Thread.Sleep(200);
            }
        }

        [Fact]
        public void DefaultOptions_IsCreatedOnce_WhenAccessedConcurrently()
        {
            var result = TestHelper.RunInDomain(CreateConfig($"""
                <dataAccessTracing traceHandler="{typeof(SlowTraceHandler).AssemblyQualifiedName}" />
                """), static () =>
            {
                DataAccessTracingOptions? first = null;
                var thread = new Thread(() => first = DataAccessTrace.DefaultOptions);
                thread.Start();
                SlowTraceHandler.Creating.WaitOne(5000);
                SlowTraceHandler.OtherThreadAccessing.Set();
                var second = DataAccessTrace.DefaultOptions;
                thread.Join();
                AppDomain.CurrentDomain.SetData(TestHelper.DomainResultKey, $"{ReferenceEquals(first, second)},{SlowTraceHandler.CreateCount}");
            });

            // 作成は 1 回だけで、後からアクセスしたスレッドは作成の完了を待って同じインスタンスを使う。
            Assert.Equal("True,1", result);
        }
    }
}
#endif
