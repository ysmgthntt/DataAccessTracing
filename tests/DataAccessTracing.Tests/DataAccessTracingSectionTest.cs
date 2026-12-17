#if NETFRAMEWORK
using System.Configuration;
using DataAccessTracing.Configuration;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Tests
{
    public partial class DataAccessTracingSectionTest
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
                      isParameterInfoValueMaskingEnabled="true"
                      isParameterValidationEnabled="true"
                      isCallerMethodCaptureEnabled="false"
                      isAsyncCallerMethodResolutionEnabled="true"
                      longOpenConnectionThreshold="00:00:30"
                      longRunningTransactionThreshold="00:01:00"
                      openConnectionCountThreshold="50">
                    <traceHandler type="{typeof(ConfiguredTraceHandler).AssemblyQualifiedName}" />
                    <sensitiveParameterNameKeywords values="secret,pin" />
                    <validationSuppressedCommandTextHashes>
                      <!-- コメントを書いても読み込める -->
                      <add hash="e004ebd5b5532a4b" />
                      <add hash="99f70e2831090acd" reason="MissingInCommandText" />
                    </validationSuppressedCommandTextHashes>
                    <validationSuppressedCallerMethods>
                      <add method="MyApp.Repository.Get" />
                      <add method="MyApp.Repository.Find" reason="MixedAndOrWithoutParentheses" />
                    </validationSuppressedCallerMethods>
                    <validationSuppressedReasons>
                      <add reason="MissingInCommandText" />
                      <add reason="MixedAndOrWithoutParentheses" />
                    </validationSuppressedReasons>
                    <stackTraceExcludedNamespacePrefixes values="System.,MyCompany.Data." />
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
            Assert.Equal(new[] { "MyApp.Repository.Get", "MyApp.Repository.Find:MixedAndOrWithoutParentheses" }, options.ValidationSuppressedCallerMethods);
            Assert.Equal(new[] { InvalidParameterReason.MissingInCommandText }, options.ValidationSuppressedParameterReasons);
            Assert.Equal(new[] { CommandTextIssue.MixedAndOrWithoutParentheses }, options.ValidationSuppressedCommandTextReasons);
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
            Assert.Empty(options.ValidationSuppressedParameterReasons);
            Assert.Empty(options.ValidationSuppressedCommandTextReasons);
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
                  <defaultOptions>
                    <sensitiveParameterNameKeywords values=" secret , pin ,, " />
                    <stackTraceExcludedNamespacePrefixes values="" />
                  </defaultOptions>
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
                  <defaultOptions>
                    <sensitiveParameterNameKeywords additional=" email , phone ,, " />
                    <stackTraceExcludedNamespacePrefixes additional="MyCompany.Data." />
                  </defaultOptions>
                </dataAccessTracing>
                """);

            Assert.Equal(initial.SensitiveParameterNameKeywords.Concat(new[] { "email", "phone" }), options.SensitiveParameterNameKeywords);
            Assert.Equal(initial.StackTraceExcludedNamespacePrefixes.Concat(new[] { "MyCompany.Data." }), options.StackTraceExcludedNamespacePrefixes);
        }

        [Fact]
        public void ApplyTo_AddsToReplacedLists()
        {
            // values と additional の両方を指定すると、置き換えた一覧に追加する。
            var options = ApplySection("""
                <dataAccessTracing>
                  <defaultOptions>
                    <sensitiveParameterNameKeywords additional="email" values="secret" />
                    <stackTraceExcludedNamespacePrefixes additional="MyCompany.Data." values="" />
                  </defaultOptions>
                </dataAccessTracing>
                """);

            Assert.Equal(new[] { "secret", "email" }, options.SensitiveParameterNameKeywords);
            Assert.Equal(new[] { "MyCompany.Data." }, options.StackTraceExcludedNamespacePrefixes);
        }

        [Fact]
        public void ApplyTo_StringLists_KeepsInitialValuesWhenAttributesOmittedAndInheritsFromParent()
        {
            var initial = DataAccessTracingOptions.CreateDefault();

            // values も additional も指定していない空要素は初期値のままにする。
            var emptyElements = ApplySection("""
                <dataAccessTracing>
                  <defaultOptions>
                    <sensitiveParameterNameKeywords />
                    <stackTraceExcludedNamespacePrefixes />
                  </defaultOptions>
                </dataAccessTracing>
                """);

            Assert.Equal(initial.SensitiveParameterNameKeywords, emptyElements.SensitiveParameterNameKeywords);
            Assert.Equal(initial.StackTraceExcludedNamespacePrefixes, emptyElements.StackTraceExcludedNamespacePrefixes);

            // 子の構成ファイルで省略しても親の構成ファイルの values (空文字を含む) を引き継ぎ、子の additional も組み合わせられる。
            var inherited = ApplyInheritedSection("""
                <dataAccessTracing>
                  <defaultOptions>
                    <sensitiveParameterNameKeywords values="secret" />
                    <stackTraceExcludedNamespacePrefixes values="" />
                  </defaultOptions>
                </dataAccessTracing>
                """, """
                <dataAccessTracing>
                  <defaultOptions>
                    <sensitiveParameterNameKeywords additional="email" />
                  </defaultOptions>
                </dataAccessTracing>
                """);

            Assert.Equal(new[] { "secret", "email" }, inherited.SensitiveParameterNameKeywords);
            Assert.Empty(inherited.StackTraceExcludedNamespacePrefixes);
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
                // 一覧系の設定は子要素で指定する (属性や必須属性の欠落・属性名の誤りは構成エラーになる)。
                """<dataAccessTracing><defaultOptions sensitiveParameterNameKeywords="secret" /></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions additionalSensitiveParameterNameKeywords="email" /></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions stackTraceExcludedNamespacePrefixes="System." /></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions additionalStackTraceExcludedNamespacePrefixes="MyCompany." /></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions><sensitiveParameterNameKeywords unknown="secret" /></defaultOptions></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions><stackTraceExcludedNamespacePrefixes unknown="System." /></defaultOptions></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions validationSuppressedCommandTextHashes="e004ebd5b5532a4b" /></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions validationSuppressedCallerMethods="MyApp.Repository.Get" /></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions><validationSuppressedCommandTextHashes><add /></validationSuppressedCommandTextHashes></defaultOptions></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions><validationSuppressedCommandTextHashes><add method="MyApp.Repository.Get" /></validationSuppressedCommandTextHashes></defaultOptions></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions><validationSuppressedCallerMethods><add /></validationSuppressedCallerMethods></defaultOptions></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions><validationSuppressedCallerMethods><add hash="e004ebd5b5532a4b" /></validationSuppressedCallerMethods></defaultOptions></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions validationSuppressedReasons="MissingInCommandText" /></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions><validationSuppressedReasons><add /></validationSuppressedReasons></defaultOptions></dataAccessTracing>""",
                """<dataAccessTracing><defaultOptions><validationSuppressedReasons><add hash="e004ebd5b5532a4b" /></validationSuppressedReasons></defaultOptions></dataAccessTracing>""",
            };
            foreach (var section in sections)
                Assert.Throws<ConfigurationErrorsException>(() => ApplySection(section));
        }
    }
}
#endif
