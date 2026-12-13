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
                      <add method="MyApp.Repository.Find" reason="MixedAndOr" />
                    </validationSuppressedCallerMethods>
                    <validationSuppressedReasons>
                      <add reason="MissingInCommandText" />
                      <add reason="MixedAndOr" />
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
            Assert.Equal(new[] { "MyApp.Repository.Get", "MyApp.Repository.Find:MixedAndOr" }, options.ValidationSuppressedCallerMethods);
            Assert.Equal(new[] { InvalidParameterReason.MissingInCommandText }, options.ValidationSuppressedInvalidParameterReasons);
            Assert.Equal(new[] { ProblematicCommandTextReason.MixedAndOr }, options.ValidationSuppressedProblematicCommandTextReasons);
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
            Assert.Empty(options.ValidationSuppressedInvalidParameterReasons);
            Assert.Empty(options.ValidationSuppressedProblematicCommandTextReasons);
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
        public void ApplyTo_ValidationSuppressions_SupportsMultipleReasonsAndDeduplicates()
        {
            var options = ApplySection("""
                <dataAccessTracing>
                  <defaultOptions>
                    <validationSuppressedCommandTextHashes>
                      <add hash=" e004ebd5b5532a4b " reason="MissingInCommandText" />
                      <add hash="e004ebd5b5532a4b" reason="DuplicateParameterName" />
                      <add hash="E004EBD5B5532A4B" reason="missingincommandtext" />
                    </validationSuppressedCommandTextHashes>
                    <validationSuppressedCallerMethods>
                      <add method=" MyApp.Repository.Get " />
                      <add method="MyApp.Repository.get" />
                      <add method="MyApp.Repository.Get" reason="MixedAndOr" />
                      <add method="MyApp.Repository.Get" reason="mixedandor" />
                    </validationSuppressedCallerMethods>
                    <validationSuppressedReasons>
                      <add reason=" MissingInCommandText " />
                      <add reason="DuplicateParameterName" />
                      <add reason="missingincommandtext" />
                    </validationSuppressedReasons>
                  </defaultOptions>
                </dataAccessTracing>
                """);

            Assert.Equal(new[] { "E004EBD5B5532A4B:missingincommandtext", "e004ebd5b5532a4b:DuplicateParameterName" }, options.ValidationSuppressedCommandTextHashes);
            Assert.Equal(new[] { "MyApp.Repository.Get", "MyApp.Repository.get", "MyApp.Repository.Get:mixedandor" }, options.ValidationSuppressedCallerMethods);
            Assert.Equal(new[] { InvalidParameterReason.MissingInCommandText, InvalidParameterReason.DuplicateParameterName }, options.ValidationSuppressedInvalidParameterReasons);
            Assert.Empty(options.ValidationSuppressedProblematicCommandTextReasons);
        }

        [Fact]
        public void ApplyTo_ValidationSuppressions_MergesWithParentConfiguration()
        {
            // 子の構成ファイルで指定しなければ親の構成ファイルの項目を引き継ぐ。
            var inherited = ApplyInheritedSection("""
                <dataAccessTracing>
                  <defaultOptions>
                    <validationSuppressedCommandTextHashes>
                      <add hash="e004ebd5b5532a4b" />
                      <add hash="99f70e2831090acd" reason="MissingInCommandText" />
                    </validationSuppressedCommandTextHashes>
                    <validationSuppressedCallerMethods>
                      <add method="MyApp.Repository.Get" />
                      <add method="MyApp.Repository.Find" reason="MixedAndOr" />
                    </validationSuppressedCallerMethods>
                    <validationSuppressedReasons>
                      <add reason="MissingInCommandText" />
                      <add reason="MixedAndOr" />
                    </validationSuppressedReasons>
                  </defaultOptions>
                </dataAccessTracing>
                """, """
                <dataAccessTracing>
                  <defaultOptions openConnectionCountThreshold="10" />
                </dataAccessTracing>
                """);

            Assert.Equal(new[] { "e004ebd5b5532a4b", "99f70e2831090acd:MissingInCommandText" }, inherited.ValidationSuppressedCommandTextHashes);
            Assert.Equal(new[] { "MyApp.Repository.Get", "MyApp.Repository.Find:MixedAndOr" }, inherited.ValidationSuppressedCallerMethods);
            Assert.Equal(new[] { InvalidParameterReason.MissingInCommandText }, inherited.ValidationSuppressedInvalidParameterReasons);
            Assert.Equal(new[] { ProblematicCommandTextReason.MixedAndOr }, inherited.ValidationSuppressedProblematicCommandTextReasons);

            // <remove> で親の項目を削除し、<add> で追加できる (ハッシュと理由は大文字・小文字を区別しない)。
            var modified = ApplyInheritedSection("""
                <dataAccessTracing>
                  <defaultOptions>
                    <validationSuppressedCommandTextHashes>
                      <add hash="e004ebd5b5532a4b" />
                      <add hash="99f70e2831090acd" reason="MissingInCommandText" />
                    </validationSuppressedCommandTextHashes>
                    <validationSuppressedCallerMethods>
                      <add method="MyApp.Repository.Get" />
                      <add method="MyApp.Repository.Find" reason="MixedAndOr" />
                    </validationSuppressedCallerMethods>
                    <validationSuppressedReasons>
                      <add reason="MissingInCommandText" />
                      <add reason="MixedAndOr" />
                    </validationSuppressedReasons>
                  </defaultOptions>
                </dataAccessTracing>
                """, """
                <dataAccessTracing>
                  <defaultOptions>
                    <validationSuppressedCommandTextHashes>
                      <remove hash="E004EBD5B5532A4B" />
                      <remove hash="99F70E2831090ACD" reason="missingincommandtext" />
                      <add hash="1111222233334444" />
                    </validationSuppressedCommandTextHashes>
                    <validationSuppressedCallerMethods>
                      <clear />
                      <add method="MyApp.Repository.Save" />
                    </validationSuppressedCallerMethods>
                    <validationSuppressedReasons>
                      <remove reason="missingincommandtext" />
                      <add reason="DuplicateParameterName" />
                    </validationSuppressedReasons>
                  </defaultOptions>
                </dataAccessTracing>
                """);

            Assert.Equal(new[] { "1111222233334444" }, modified.ValidationSuppressedCommandTextHashes);
            Assert.Equal(new[] { "MyApp.Repository.Save" }, modified.ValidationSuppressedCallerMethods);
            Assert.Equal(new[] { InvalidParameterReason.DuplicateParameterName }, modified.ValidationSuppressedInvalidParameterReasons);
            Assert.Equal(new[] { ProblematicCommandTextReason.MixedAndOr }, modified.ValidationSuppressedProblematicCommandTextReasons);

            // <clear /> のみなら空の一覧になる。
            var cleared = ApplyInheritedSection("""
                <dataAccessTracing>
                  <defaultOptions>
                    <validationSuppressedCommandTextHashes>
                      <add hash="e004ebd5b5532a4b" />
                    </validationSuppressedCommandTextHashes>
                    <validationSuppressedReasons>
                      <add reason="MissingInCommandText" />
                    </validationSuppressedReasons>
                  </defaultOptions>
                </dataAccessTracing>
                """, """
                <dataAccessTracing>
                  <defaultOptions>
                    <validationSuppressedCommandTextHashes>
                      <clear />
                    </validationSuppressedCommandTextHashes>
                    <validationSuppressedReasons>
                      <clear />
                    </validationSuppressedReasons>
                  </defaultOptions>
                </dataAccessTracing>
                """);

            Assert.Empty(cleared.ValidationSuppressedCommandTextHashes);
            Assert.Empty(cleared.ValidationSuppressedInvalidParameterReasons);
            Assert.Empty(cleared.ValidationSuppressedProblematicCommandTextReasons);
        }

        [Fact]
        public void ApplyTo_ValidationSuppressions_KeepsExistingWhenOmittedAndClearsWhenEmpty()
        {
            // 要素を省略したときは既存の値を維持し、空要素を指定したときは空の一覧にする。
            var preserved = LoadSection("<dataAccessTracing><defaultOptions /></dataAccessTracing>", section =>
            {
                var options = new DataAccessTracingOptions(DataAccessTracingOptions.CreateDefault())
                {
                    ValidationSuppressedCommandTextHashes = ["e004ebd5b5532a4b"],
                    ValidationSuppressedCallerMethods = ["MyApp.Repository.Get"],
                    ValidationSuppressedInvalidParameterReasons = [InvalidParameterReason.MissingInCommandText],
                    ValidationSuppressedProblematicCommandTextReasons = [ProblematicCommandTextReason.MixedAndOr],
                };
                section.ApplyTo(options);
                return options;
            });
            Assert.Equal(new[] { "e004ebd5b5532a4b" }, preserved.ValidationSuppressedCommandTextHashes);
            Assert.Equal(new[] { "MyApp.Repository.Get" }, preserved.ValidationSuppressedCallerMethods);
            Assert.Equal(new[] { InvalidParameterReason.MissingInCommandText }, preserved.ValidationSuppressedInvalidParameterReasons);
            Assert.Equal(new[] { ProblematicCommandTextReason.MixedAndOr }, preserved.ValidationSuppressedProblematicCommandTextReasons);

            var emptied = LoadSection("""
                <dataAccessTracing>
                  <defaultOptions>
                    <validationSuppressedCommandTextHashes />
                    <validationSuppressedCallerMethods />
                    <validationSuppressedReasons />
                  </defaultOptions>
                </dataAccessTracing>
                """, section =>
            {
                var options = new DataAccessTracingOptions(DataAccessTracingOptions.CreateDefault())
                {
                    ValidationSuppressedCommandTextHashes = ["e004ebd5b5532a4b"],
                    ValidationSuppressedCallerMethods = ["MyApp.Repository.Get"],
                    ValidationSuppressedInvalidParameterReasons = [InvalidParameterReason.MissingInCommandText],
                    ValidationSuppressedProblematicCommandTextReasons = [ProblematicCommandTextReason.MixedAndOr],
                };
                section.ApplyTo(options);
                return options;
            });
            Assert.Empty(emptied.ValidationSuppressedCommandTextHashes);
            Assert.Empty(emptied.ValidationSuppressedCallerMethods);
            Assert.Empty(emptied.ValidationSuppressedInvalidParameterReasons);
            Assert.Empty(emptied.ValidationSuppressedProblematicCommandTextReasons);
        }

        [Fact]
        public void ApplyTo_ThrowsWithLocation_WhenValidationSuppressedCommandTextHashIsInvalid()
        {
            // 2 行目の <add> の行番号 (CreateConfig 6 行目のセクションから 4 行後 = 10 行目) が報告される。
            var invalidHash = Assert.Throws<ConfigurationErrorsException>(() => ApplySection("""
                <dataAccessTracing>
                  <defaultOptions>
                    <validationSuppressedCommandTextHashes>
                      <add hash="e004ebd5b5532a4b" />
                      <add hash="e004ebd5b5532a4b:MissingInCommandText" />
                    </validationSuppressedCommandTextHashes>
                  </defaultOptions>
                </dataAccessTracing>
                """));

            Assert.Contains("'hash'", invalidHash.Message);
            Assert.Equal(10, invalidHash.Line);

            // reason の誤り・空文字・複数指定は reason 属性のエラーとして該当行を報告する。
            foreach (var reason in new[] { "UnknownReason", "", "MissingInCommandText, MixedAndOr" })
            {
                var invalidReason = Assert.Throws<ConfigurationErrorsException>(() => ApplySection($"""
                    <dataAccessTracing>
                      <defaultOptions>
                        <validationSuppressedCommandTextHashes>
                          <add hash="e004ebd5b5532a4b" />
                          <add hash="99f70e2831090acd" reason="{reason}" />
                        </validationSuppressedCommandTextHashes>
                      </defaultOptions>
                    </dataAccessTracing>
                    """));

                Assert.Contains("'reason'", invalidReason.Message);
                Assert.Equal(10, invalidReason.Line);
            }
        }

        [Fact]
        public void ApplyTo_ThrowsWithLocation_WhenValidationSuppressedCallerMethodIsInvalid()
        {
            foreach (var method in new[] { "Get", "MyApp.Repository.Get:MixedAndOr", "" })
            {
                var invalidMethod = Assert.Throws<ConfigurationErrorsException>(() => ApplySection($"""
                    <dataAccessTracing>
                      <defaultOptions>
                        <validationSuppressedCallerMethods>
                          <add method="MyApp.Repository.Get" />
                          <add method="{method}" />
                        </validationSuppressedCallerMethods>
                      </defaultOptions>
                    </dataAccessTracing>
                    """));

                Assert.Contains("'method'", invalidMethod.Message);
                Assert.Equal(10, invalidMethod.Line);
            }

            var invalidReason = Assert.Throws<ConfigurationErrorsException>(() => ApplySection("""
                <dataAccessTracing>
                  <defaultOptions>
                    <validationSuppressedCallerMethods>
                      <add method="MyApp.Repository.Get" />
                      <add method="MyApp.Repository.Find" reason="UnknownReason" />
                    </validationSuppressedCallerMethods>
                  </defaultOptions>
                </dataAccessTracing>
                """));

            Assert.Contains("'reason'", invalidReason.Message);
            Assert.Equal(10, invalidReason.Line);
        }

        [Fact]
        public void ApplyTo_ThrowsWithLocation_WhenValidationSuppressedReasonIsInvalid()
        {
            foreach (var reason in new[] { "UnknownReason", "", "1", "MissingInCommandText, MixedAndOr" })
            {
                var invalidReason = Assert.Throws<ConfigurationErrorsException>(() => ApplySection($"""
                    <dataAccessTracing>
                      <defaultOptions>
                        <validationSuppressedReasons>
                          <add reason="MissingInCommandText" />
                          <add reason="{reason}" />
                        </validationSuppressedReasons>
                      </defaultOptions>
                    </dataAccessTracing>
                    """));

                Assert.Contains("'reason'", invalidReason.Message);
                Assert.Equal(10, invalidReason.Line);
            }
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
        public void ApplyTo_DoesNotInheritTraceHandlerAttributes_WhenChildChangesType()
        {
            // 親と異なる型に差し替えたときは、親の属性を引き継がない。
            var replaced = ApplyInheritedSection($"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(ConfigurableTraceHandler).AssemblyQualifiedName}" flag="true" count="1" />
                  </defaultOptions>
                </dataAccessTracing>
                """, $"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(ConfiguredTraceHandler).AssemblyQualifiedName}" />
                  </defaultOptions>
                </dataAccessTracing>
                """);
            Assert.IsType<ConfiguredTraceHandler>(replaced.TraceHandler);

            // type より前に子自身の属性が書かれていても、子自身の属性だけが設定される。
            var replacedWithOwnAttribute = ApplyInheritedSection($"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(ConfigurableTraceHandler).AssemblyQualifiedName}" flag="true" count="1" />
                  </defaultOptions>
                </dataAccessTracing>
                """, $"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler hidden="abc" type="{typeof(DerivedTraceHandlerWithProperties).AssemblyQualifiedName}" />
                  </defaultOptions>
                </dataAccessTracing>
                """);
            var derived = Assert.IsType<DerivedTraceHandlerWithProperties>(replacedWithOwnAttribute.TraceHandler);
            Assert.Equal("abc", derived.Hidden);

            // 親と同じ型を明示したときは、親の属性を引き継いでマージする。
            var sameType = ApplyInheritedSection($"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(ConfigurableTraceHandler).AssemblyQualifiedName}" flag="true" count="1" />
                  </defaultOptions>
                </dataAccessTracing>
                """, $"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(ConfigurableTraceHandler).AssemblyQualifiedName}" count="2" />
                  </defaultOptions>
                </dataAccessTracing>
                """);
            var merged = Assert.IsType<ConfigurableTraceHandler>(sameType.TraceHandler);
            Assert.True(merged.Flag);
            Assert.Equal(2, merged.Count);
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

        // ---- DefaultDataAccessTraceHandler の初期値 ----

        [Fact]
        public void DefaultDataAccessTraceHandler_UsesConfigurationAsInitialValue()
        {
            var result = TestHelper.RunInDomain(CreateConfig("""
                <dataAccessTracing>
                  <defaultDataAccessTraceHandler isCommandExceptionTraceEnabled="true" isValidationExceptionEnabled="false" />
                </dataAccessTracing>
                """), static () =>
            {
                // コードで作成したインスタンス、派生クラス、DefaultOptions のハンドラーのすべてに反映する。
                var direct = new DefaultDataAccessTraceHandler();
                var derived = new DerivedDefaultTraceHandler();
                var defaultHandler = (DefaultDataAccessTraceHandler)DataAccessTrace.DefaultOptions.TraceHandler;
                AppDomain.CurrentDomain.SetData(TestHelper.DomainResultKey, string.Join(",", new[]
                {
                    direct.IsCommandExceptionTraceEnabled.ToString(),
                    derived.IsCommandExceptionTraceEnabled.ToString(),
                    defaultHandler.IsCommandExceptionTraceEnabled.ToString(),
                    direct.IsValidationExceptionEnabled.ToString(),
                    derived.IsValidationExceptionEnabled.ToString(),
                    defaultHandler.IsValidationExceptionEnabled.ToString(),
                }));
            });

            Assert.Equal("True,True,True,False,False,False", result);
        }

        [Fact]
        public void DefaultDataAccessTraceHandler_IsOverriddenByTraceHandlerElement()
        {
            var result = TestHelper.RunInDomain(CreateConfig($"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(DefaultDataAccessTraceHandler).AssemblyQualifiedName}" isCommandExceptionTraceEnabled="false" isValidationExceptionEnabled="true" />
                  </defaultOptions>
                  <defaultDataAccessTraceHandler isCommandExceptionTraceEnabled="true" isValidationExceptionEnabled="false" />
                </dataAccessTracing>
                """), static () =>
            {
                // traceHandler 要素の値は、DefaultOptions のハンドラーだけに反映する。
                var defaultHandler = (DefaultDataAccessTraceHandler)DataAccessTrace.DefaultOptions.TraceHandler;
                var direct = new DefaultDataAccessTraceHandler();
                AppDomain.CurrentDomain.SetData(TestHelper.DomainResultKey, string.Join(",", new[]
                {
                    defaultHandler.IsCommandExceptionTraceEnabled.ToString(),
                    direct.IsCommandExceptionTraceEnabled.ToString(),
                    defaultHandler.IsValidationExceptionEnabled.ToString(),
                    direct.IsValidationExceptionEnabled.ToString(),
                }));
            });

            Assert.Equal("False,True,True,False", result);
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

        [Fact]
        public void ApplyTo_DefaultDataAccessTraceHandler_KeepsValueWhenAttributeOmitted()
        {
            var preserved = LoadSection("<dataAccessTracing><defaultDataAccessTraceHandler /></dataAccessTracing>", section =>
            {
                var handler = new DefaultDataAccessTraceHandler
                {
                    IsCommandExceptionTraceEnabled = true,
                    IsValidationExceptionEnabled = false,
                };
                section.ApplyTo(handler);
                return handler;
            });
            Assert.True(preserved.IsCommandExceptionTraceEnabled);
            Assert.False(preserved.IsValidationExceptionEnabled);

            var explicitValues = LoadSection("""<dataAccessTracing><defaultDataAccessTraceHandler isCommandExceptionTraceEnabled="false" isValidationExceptionEnabled="true" /></dataAccessTracing>""", section =>
            {
                var handler = new DefaultDataAccessTraceHandler
                {
                    IsCommandExceptionTraceEnabled = true,
                    IsValidationExceptionEnabled = false,
                };
                section.ApplyTo(handler);
                return handler;
            });
            Assert.False(explicitValues.IsCommandExceptionTraceEnabled);
            Assert.True(explicitValues.IsValidationExceptionEnabled);

            var invalidValue = Assert.Throws<ConfigurationErrorsException>(() => LoadSection("""
                <dataAccessTracing>
                  <defaultDataAccessTraceHandler isValidationExceptionEnabled="yes" />
                </dataAccessTracing>
                """, section =>
            {
                section.ApplyTo(new DefaultDataAccessTraceHandler());
                return 0;
            }));
            Assert.Equal(7, invalidValue.Line);
        }
    }
}
#endif
