#if NETFRAMEWORK
using System.Configuration;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class DataAccessTracingSectionTest
    {
        // ---- DefaultOptions への反映 ----
        // DefaultOptions は一度作成するとやり直せないため、構成ファイルを指定した別の AppDomain で実行する。

        [Fact]
        public void DefaultOptions_UsesConfiguration()
        {
            var result = TestHelper.RunInDomain(CreateConfig("""
                <dataAccessTracing>
                  <defaultOptions isParameterValidationEnabled="true" openConnectionCountThreshold="10" />
                </dataAccessTracing>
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
                <dataAccessTracing>
                  <defaultOptions longOpenConnectionThreshold="-00:00:01" />
                </dataAccessTracing>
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
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(ReentrantTraceHandler).AssemblyQualifiedName}" />
                  </defaultOptions>
                </dataAccessTracing>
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
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(SlowTraceHandler).AssemblyQualifiedName}" />
                  </defaultOptions>
                </dataAccessTracing>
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

        [Fact]
        public void DefaultOptions_Throws_WhenSectionTypeIsInvalid()
        {
            var result = TestHelper.RunInDomain("""
                <?xml version="1.0" encoding="utf-8" ?>
                <configuration>
                  <configSections>
                    <section name="dataAccessTracing" type="System.Configuration.NameValueSectionHandler" />
                  </configSections>
                  <dataAccessTracing />
                </configuration>
                """, static () =>
            {
                string result;
                try
                {
                    result = "No exception: " + DataAccessTrace.DefaultOptions;
                }
                catch (ConfigurationErrorsException ex)
                {
                    result = ex.GetType().Name + ": " + ex.Message;
                }
                AppDomain.CurrentDomain.SetData(TestHelper.DomainResultKey, result);
            });

            Assert.StartsWith("ConfigurationErrorsException:", result);
            Assert.Contains("dataAccessTracing", result);
        }
    }
}
#endif
