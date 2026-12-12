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

        // traceHandler 要素の属性で設定するプロパティを持つハンドラー。
        private sealed class ConfigurableTraceHandler : DataAccessTraceHandler
        {
            private int _positive = 1;

            public bool Flag { get; set; }
            public int Count { get; set; }
            public TimeSpan Interval { get; set; }
            public ParameterBindingMode Mode { get; set; }
            public string? Text { get; set; }
            public int ReadOnlyValue => 0;
            public int Positive
            {
                get => _positive;
                set => _positive = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
            }
            public string this[int index]
            {
                get => "";
                set { }
            }
        }

        private sealed class DerivedDefaultTraceHandler : DefaultDataAccessTraceHandler { }

        private class BaseTraceHandlerWithProperties : DataAccessTraceHandler
        {
            public int Hidden { get; set; }
            public virtual int Overridden { get; set; }
        }

        // 基底クラスのプロパティを new で隠したり、get だけを override したりしたハンドラー。
        private sealed class DerivedTraceHandlerWithProperties : BaseTraceHandlerWithProperties
        {
            public new string? Hidden { get; set; }
            public override int Overridden => base.Overridden;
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

        // 親の構成ファイル (machine.config の代わり) でセクションを登録して設定し、子の構成ファイルで一部を指定したセクションを、初期値のオプションに反映して返す。
        private static DataAccessTracingOptions ApplyInheritedSection(string parentSectionXml, string childSectionXml)
            => TestHelper.UseTemporaryConfigFile(CreateConfig(parentSectionXml), parentPath =>
                TestHelper.UseTemporaryConfigFile($"""
                    <?xml version="1.0" encoding="utf-8" ?>
                    <configuration>
                      {childSectionXml}
                    </configuration>
                    """, childPath =>
                {
                    var fileMap = new ExeConfigurationFileMap { MachineConfigFilename = parentPath, ExeConfigFilename = childPath };
                    var config = ConfigurationManager.OpenMappedExeConfiguration(fileMap, ConfigurationUserLevel.None);
                    var options = new DataAccessTracingOptions(DataAccessTracingOptions.CreateDefault());
                    ((DataAccessTracingSection)config.GetSection("dataAccessTracing")).ApplyTo(options);
                    return options;
                }));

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
                <dataAccessTracing>
                  <defaultOptions
                      parameterBindingMode="OraclePositional"
                      sensitiveParameterNameKeywords="secret,pin"
                      isParameterInfoValueMaskingEnabled="true"
                      isParameterValidationEnabled="true"
                      validationSuppressedCommandTextHashes="e004ebd5b5532a4b, 99f70e2831090acd:MissingInCommandText"
                      validationSuppressedCallerMethods="MyApp.Repository.Get, MyApp.Repository.Find:MixedAndOr"
                      isCallerMethodCaptureEnabled="false"
                      stackTraceExcludedNamespacePrefixes="System.,MyCompany.Data."
                      isAsyncCallerMethodResolutionEnabled="true"
                      longOpenConnectionThreshold="00:00:30"
                      longRunningTransactionThreshold="00:01:00"
                      openConnectionCountThreshold="50">
                    <traceHandler type="{typeof(ConfiguredTraceHandler).AssemblyQualifiedName}" />
                  </defaultOptions>
                </dataAccessTracing>
                """);

            Assert.IsType<ConfiguredTraceHandler>(options.TraceHandler);
            Assert.Equal(ParameterBindingMode.OraclePositional, options.ParameterBindingMode);
            Assert.Equal(new[] { "secret", "pin" }, options.SensitiveParameterNameKeywords);
            Assert.True(options.IsParameterInfoValueMaskingEnabled);
            Assert.True(options.IsParameterValidationEnabled);
            // 実験中
            //Assert.True(options.IsCommandTextValidationEnabled);
            Assert.Equal(new[] { "e004ebd5b5532a4b", "99f70e2831090acd:MissingInCommandText" }, options.ValidationSuppressedCommandTextHashes);
            Assert.Equal(new[] { "MyApp.Repository.Get", "MyApp.Repository.Find:MixedAndOr" }, options.ValidationSuppressedCallerMethods);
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

            var options = ApplySection("""<dataAccessTracing><defaultOptions openConnectionCountThreshold="10" /></dataAccessTracing>""");

            Assert.IsType<DefaultDataAccessTraceHandler>(options.TraceHandler);
            Assert.Equal(ParameterBindingMode.Named, options.ParameterBindingMode);
            Assert.Equal(initial.SensitiveParameterNameKeywords, options.SensitiveParameterNameKeywords);
            Assert.False(options.IsParameterInfoValueMaskingEnabled);
            Assert.False(options.IsParameterValidationEnabled);
            Assert.False(options.IsCommandTextValidationEnabled);
            Assert.Empty(options.ValidationSuppressedCommandTextHashes);
            Assert.Empty(options.ValidationSuppressedCallerMethods);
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
                <dataAccessTracing>
                  <defaultOptions sensitiveParameterNameKeywords=" secret , pin ,, " stackTraceExcludedNamespacePrefixes="" />
                </dataAccessTracing>
                """);

            Assert.Equal(new[] { "secret", "pin" }, options.SensitiveParameterNameKeywords);
            Assert.Empty(options.StackTraceExcludedNamespacePrefixes);
        }

        [Fact]
        public void ApplyTo_AddsToInitialLists()
        {
            var initial = DataAccessTracingOptions.CreateDefault();

            var options = ApplySection("""
                <dataAccessTracing>
                  <defaultOptions additionalSensitiveParameterNameKeywords=" email , phone ,, " additionalStackTraceExcludedNamespacePrefixes="MyCompany.Data." />
                </dataAccessTracing>
                """);

            Assert.Equal(initial.SensitiveParameterNameKeywords.Concat(new[] { "email", "phone" }), options.SensitiveParameterNameKeywords);
            Assert.Equal(initial.StackTraceExcludedNamespacePrefixes.Concat(new[] { "MyCompany.Data." }), options.StackTraceExcludedNamespacePrefixes);
        }

        [Fact]
        public void ApplyTo_AddsToReplacedLists()
        {
            // 置き換え用の属性と両方を指定すると、置き換えた一覧に追加する。
            var options = ApplySection("""
                <dataAccessTracing>
                  <defaultOptions
                      additionalSensitiveParameterNameKeywords="email"
                      sensitiveParameterNameKeywords="secret"
                      additionalStackTraceExcludedNamespacePrefixes="MyCompany.Data."
                      stackTraceExcludedNamespacePrefixes="" />
                </dataAccessTracing>
                """);

            Assert.Equal(new[] { "secret", "email" }, options.SensitiveParameterNameKeywords);
            Assert.Equal(new[] { "MyCompany.Data." }, options.StackTraceExcludedNamespacePrefixes);
        }

        [Fact]
        public void ApplyTo_ThrowsWithLocation_WhenValueIsOutOfRange()
        {
            var exception = Assert.Throws<ConfigurationErrorsException>(() => ApplySection("""
                <dataAccessTracing>
                  <defaultOptions longOpenConnectionThreshold="-00:00:01" />
                </dataAccessTracing>
                """));

            Assert.Contains("'longOpenConnectionThreshold'", exception.Message);
            Assert.IsType<ArgumentOutOfRangeException>(exception.InnerException);
            // CreateConfig の 6 行目にセクションがあり、次の行に defaultOptions 要素がある。
            Assert.Equal(7, exception.Line);
        }

        [Fact]
        public void ApplyTo_ThrowsWithLocation_WhenValidationSuppressedCommandTextHashIsInvalid()
        {
            // 一覧の値は DefaultOptions に設定するときに検証するため、 DefaultOptions と同じく作成したオプションに反映する。
            // 値の検証は凍結の確認より先に行うため、プロバイダーの置き換え後でも ArgumentException になる。
            var exception = Assert.Throws<ConfigurationErrorsException>(() => LoadSection("""
                <dataAccessTracing>
                  <defaultOptions validationSuppressedCommandTextHashes="e004ebd5b5532a4b:UnknownReason" />
                </dataAccessTracing>
                """, section =>
                {
                    var options = DataAccessTracingOptions.CreateDefault();
                    section.ApplyTo(options);
                    return options;
                }));

            Assert.Contains("'validationSuppressedCommandTextHashes'", exception.Message);
            Assert.IsType<ArgumentException>(exception.InnerException);
            Assert.Equal(7, exception.Line);
        }

        [Fact]
        public void ApplyTo_ThrowsWithLocation_WhenValidationSuppressedCallerMethodIsInvalid()
        {
            // ValidationSuppressedCommandTextHashes と同じく、作成したオプションに反映して検証する。
            var exception = Assert.Throws<ConfigurationErrorsException>(() => LoadSection("""
                <dataAccessTracing>
                  <defaultOptions validationSuppressedCallerMethods="Get" />
                </dataAccessTracing>
                """, section =>
                {
                    var options = DataAccessTracingOptions.CreateDefault();
                    section.ApplyTo(options);
                    return options;
                }));

            Assert.Contains("'validationSuppressedCallerMethods'", exception.Message);
            Assert.IsType<ArgumentException>(exception.InnerException);
            Assert.Equal(7, exception.Line);
        }

        [Fact]
        public void ApplyTo_Throws_WhenTraceHandlerCannotBeCreated()
        {
            var exception = Assert.Throws<ConfigurationErrorsException>(() => ApplySection($"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(TraceHandlerWithoutDefaultConstructor).AssemblyQualifiedName}" />
                  </defaultOptions>
                </dataAccessTracing>
                """));

            Assert.Contains("cannot be created", exception.Message);
            Assert.IsType<MissingMethodException>(exception.InnerException);
            // CreateConfig の 6 行目にセクションがあり、その 2 行後に traceHandler 要素がある。
            Assert.Equal(8, exception.Line);
        }

        [Fact]
        public void ApplyTo_SetsTraceHandlerProperties()
        {
            var options = ApplySection($"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(ConfigurableTraceHandler).AssemblyQualifiedName}"
                        flag="true" count="5" interval="00:00:30" mode="OraclePositional" text="abc" />
                  </defaultOptions>
                </dataAccessTracing>
                """);

            var handler = Assert.IsType<ConfigurableTraceHandler>(options.TraceHandler);
            Assert.True(handler.Flag);
            Assert.Equal(5, handler.Count);
            Assert.Equal(TimeSpan.FromSeconds(30), handler.Interval);
            Assert.Equal(ParameterBindingMode.OraclePositional, handler.Mode);
            Assert.Equal("abc", handler.Text);
        }

        [Fact]
        public void ApplyTo_SetsMostDerivedTraceHandlerProperties()
        {
            // C# と同じく、new で隠したプロパティは派生クラスのものを使い、get だけを override したプロパティは基底クラスの set アクセサーを使う。
            var options = ApplySection($"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(DerivedTraceHandlerWithProperties).AssemblyQualifiedName}" hidden="abc" overridden="3" />
                  </defaultOptions>
                </dataAccessTracing>
                """);

            var handler = Assert.IsType<DerivedTraceHandlerWithProperties>(options.TraceHandler);
            Assert.Equal("abc", handler.Hidden);
            Assert.Equal(0, ((BaseTraceHandlerWithProperties)handler).Hidden);
            Assert.Equal(3, handler.Overridden);
        }

        [Fact]
        public void ApplyTo_UsesTraceHandlerOfParentConfiguration()
        {
            // 子の構成ファイルで traceHandler 要素を指定しなくても、親の構成ファイルのハンドラーを使う。
            var options = ApplyInheritedSection($"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(ConfigurableTraceHandler).AssemblyQualifiedName}" flag="true" />
                  </defaultOptions>
                </dataAccessTracing>
                """, """
                <dataAccessTracing>
                  <defaultOptions openConnectionCountThreshold="10" />
                </dataAccessTracing>
                """);

            Assert.True(Assert.IsType<ConfigurableTraceHandler>(options.TraceHandler).Flag);
            Assert.Equal(10, options.OpenConnectionCountThreshold);
        }

        [Fact]
        public void ApplyTo_MergesTraceHandlerAttributesWithParentConfiguration()
        {
            // 子の構成ファイルで指定した属性だけを上書きし、指定していない属性は親の構成ファイルの値を使う。
            var options = ApplyInheritedSection($"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(ConfigurableTraceHandler).AssemblyQualifiedName}" flag="true" count="1" />
                  </defaultOptions>
                </dataAccessTracing>
                """, """
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler count="2" text="child" />
                  </defaultOptions>
                </dataAccessTracing>
                """);

            var handler = Assert.IsType<ConfigurableTraceHandler>(options.TraceHandler);
            Assert.True(handler.Flag);
            Assert.Equal(2, handler.Count);
            Assert.Equal("child", handler.Text);
        }

        [Fact]
        public void ApplyTo_Throws_WhenTraceHandlerAttributeDoesNotMatchProperty()
        {
            // 存在しないプロパティ、先頭が大文字の属性名、set できないプロパティ、インデクサーは設定できない。
            foreach (var attribute in new[] { "unknown", "Flag", "readOnlyValue", "item" })
            {
                var exception = Assert.Throws<ConfigurationErrorsException>(() => ApplySection($"""
                    <dataAccessTracing>
                      <defaultOptions>
                        <traceHandler type="{typeof(ConfigurableTraceHandler).AssemblyQualifiedName}" {attribute}="1" />
                      </defaultOptions>
                    </dataAccessTracing>
                    """));

                Assert.Contains($"'{attribute}'", exception.Message);
                Assert.Equal(8, exception.Line);
            }
        }

        [Fact]
        public void ApplyTo_Throws_WhenTraceHandlerPropertyValueIsInvalid()
        {
            var conversion = Assert.Throws<ConfigurationErrorsException>(() => ApplySection($"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(ConfigurableTraceHandler).AssemblyQualifiedName}" count="abc" />
                  </defaultOptions>
                </dataAccessTracing>
                """));
            Assert.Contains("'count'", conversion.Message);
            Assert.Equal(8, conversion.Line);

            // set アクセサーの例外は、TargetInvocationException を除いた原因の例外になる。
            var setter = Assert.Throws<ConfigurationErrorsException>(() => ApplySection($"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(ConfigurableTraceHandler).AssemblyQualifiedName}" positive="0" />
                  </defaultOptions>
                </dataAccessTracing>
                """));
            Assert.Contains("'positive'", setter.Message);
            Assert.IsType<ArgumentOutOfRangeException>(setter.InnerException);
        }

        [Fact]
        public void Load_Throws_WhenAttributeIsInvalid()
        {
            // 型や値の誤り、属性名の誤りは、構成の読み込みで例外になる。
            var sections = new[]
            {
                $"""<dataAccessTracing><defaultOptions><traceHandler type="{typeof(string).AssemblyQualifiedName}" /></defaultOptions></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions><traceHandler type="No.Such.TraceHandler, No.Such.Assembly" /></defaultOptions></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions><traceHandler /></defaultOptions></dataAccessTracing>""",
                """<dataAccessTracing><defaultDataAccessTraceHandler unknown="true" /></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions parameterBindingMode="Unknown" /></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions isParameterValidationEnabled="yes" /></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions isParameterValidationEnable="true" /></dataAccessTracing>""",
                // オプションの属性と traceHandler 要素は defaultOptions 要素にだけ書ける。
                """<dataAccessTracing isParameterValidationEnabled="true" />""",
                """<dataAccessTracing><traceHandler type="MyApp.MyTraceHandler, MyApp" /></dataAccessTracing>""",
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

        // ---- DefaultDataAccessTraceHandler の初期値 ----

        [Fact]
        public void DefaultDataAccessTraceHandler_UsesConfigurationAsInitialValue()
        {
            var result = TestHelper.RunInDomain(CreateConfig("""
                <dataAccessTracing>
                  <defaultDataAccessTraceHandler isCommandExceptionTraceEnabled="true" />
                </dataAccessTracing>
                """), static () =>
            {
                // コードで作成したインスタンス、派生クラス、DefaultOptions のハンドラーのすべてに反映する。
                AppDomain.CurrentDomain.SetData(TestHelper.DomainResultKey, string.Join(",", new[]
                {
                    new DefaultDataAccessTraceHandler().IsCommandExceptionTraceEnabled.ToString(),
                    new DerivedDefaultTraceHandler().IsCommandExceptionTraceEnabled.ToString(),
                    ((DefaultDataAccessTraceHandler)DataAccessTrace.DefaultOptions.TraceHandler).IsCommandExceptionTraceEnabled.ToString(),
                }));
            });

            Assert.Equal("True,True,True", result);
        }

        [Fact]
        public void DefaultDataAccessTraceHandler_IsOverriddenByTraceHandlerElement()
        {
            var result = TestHelper.RunInDomain(CreateConfig($"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(DefaultDataAccessTraceHandler).AssemblyQualifiedName}" isCommandExceptionTraceEnabled="false" />
                  </defaultOptions>
                  <defaultDataAccessTraceHandler isCommandExceptionTraceEnabled="true" />
                </dataAccessTracing>
                """), static () =>
            {
                // traceHandler 要素の値は、DefaultOptions のハンドラーだけに反映する。
                AppDomain.CurrentDomain.SetData(TestHelper.DomainResultKey, string.Join(",", new[]
                {
                    ((DefaultDataAccessTraceHandler)DataAccessTrace.DefaultOptions.TraceHandler).IsCommandExceptionTraceEnabled.ToString(),
                    new DefaultDataAccessTraceHandler().IsCommandExceptionTraceEnabled.ToString(),
                }));
            });

            Assert.Equal("False,True", result);
        }

        [Fact]
        public void DefaultDataAccessTraceHandler_Throws_WhenConfigurationIsInvalid()
        {
            var result = TestHelper.RunInDomain(CreateConfig("""
                <dataAccessTracing>
                  <defaultDataAccessTraceHandler isCommandExceptionTraceEnabled="yes" />
                </dataAccessTracing>
                """), static () =>
            {
                // 値の誤りは値を参照する作成時に、構成ファイルの位置を含む例外になる。
                string result;
                try
                {
                    result = "No exception: " + new DefaultDataAccessTraceHandler();
                }
                catch (ConfigurationErrorsException ex)
                {
                    result = $"{ex.GetType().Name},{ex.Line}";
                }
                AppDomain.CurrentDomain.SetData(TestHelper.DomainResultKey, result);
            });

            // CreateConfig の 6 行目にセクションがあり、次の行に defaultDataAccessTraceHandler 要素がある。
            Assert.Equal("ConfigurationErrorsException,7", result);
        }
    }
}
#endif
