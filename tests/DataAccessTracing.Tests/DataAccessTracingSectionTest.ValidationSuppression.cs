#if NETFRAMEWORK
using System.Configuration;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Tests
{
    public partial class DataAccessTracingSectionTest
    {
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
                      <add method="MyApp.Repository.Get" reason="MixedAndOrWithoutParentheses" />
                      <add method="MyApp.Repository.Get" reason="mixedandorwithoutparentheses" />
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
            Assert.Equal(new[] { "MyApp.Repository.Get", "MyApp.Repository.get", "MyApp.Repository.Get:mixedandorwithoutparentheses" }, options.ValidationSuppressedCallerMethods);
            Assert.Equal(new[] { InvalidParameterReason.MissingInCommandText, InvalidParameterReason.DuplicateParameterName }, options.ValidationSuppressedParameterReasons);
            Assert.Empty(options.ValidationSuppressedCommandTextReasons);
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
                      <add method="MyApp.Repository.Find" reason="MixedAndOrWithoutParentheses" />
                    </validationSuppressedCallerMethods>
                    <validationSuppressedReasons>
                      <add reason="MissingInCommandText" />
                      <add reason="MixedAndOrWithoutParentheses" />
                    </validationSuppressedReasons>
                  </defaultOptions>
                </dataAccessTracing>
                """, """
                <dataAccessTracing>
                  <defaultOptions openConnectionCountThreshold="10" />
                </dataAccessTracing>
                """);

            Assert.Equal(new[] { "e004ebd5b5532a4b", "99f70e2831090acd:MissingInCommandText" }, inherited.ValidationSuppressedCommandTextHashes);
            Assert.Equal(new[] { "MyApp.Repository.Get", "MyApp.Repository.Find:MixedAndOrWithoutParentheses" }, inherited.ValidationSuppressedCallerMethods);
            Assert.Equal(new[] { InvalidParameterReason.MissingInCommandText }, inherited.ValidationSuppressedParameterReasons);
            Assert.Equal(new[] { CommandTextIssue.MixedAndOrWithoutParentheses }, inherited.ValidationSuppressedCommandTextReasons);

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
                      <add method="MyApp.Repository.Find" reason="MixedAndOrWithoutParentheses" />
                    </validationSuppressedCallerMethods>
                    <validationSuppressedReasons>
                      <add reason="MissingInCommandText" />
                      <add reason="MixedAndOrWithoutParentheses" />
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
            Assert.Equal(new[] { InvalidParameterReason.DuplicateParameterName }, modified.ValidationSuppressedParameterReasons);
            Assert.Equal(new[] { CommandTextIssue.MixedAndOrWithoutParentheses }, modified.ValidationSuppressedCommandTextReasons);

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
            Assert.Empty(cleared.ValidationSuppressedParameterReasons);
            Assert.Empty(cleared.ValidationSuppressedCommandTextReasons);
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
                    ValidationSuppressedParameterReasons = [InvalidParameterReason.MissingInCommandText],
                    ValidationSuppressedCommandTextReasons = [CommandTextIssue.MixedAndOrWithoutParentheses],
                };
                section.ApplyTo(options);
                return options;
            });
            Assert.Equal(new[] { "e004ebd5b5532a4b" }, preserved.ValidationSuppressedCommandTextHashes);
            Assert.Equal(new[] { "MyApp.Repository.Get" }, preserved.ValidationSuppressedCallerMethods);
            Assert.Equal(new[] { InvalidParameterReason.MissingInCommandText }, preserved.ValidationSuppressedParameterReasons);
            Assert.Equal(new[] { CommandTextIssue.MixedAndOrWithoutParentheses }, preserved.ValidationSuppressedCommandTextReasons);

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
                    ValidationSuppressedParameterReasons = [InvalidParameterReason.MissingInCommandText],
                    ValidationSuppressedCommandTextReasons = [CommandTextIssue.MixedAndOrWithoutParentheses],
                };
                section.ApplyTo(options);
                return options;
            });
            Assert.Empty(emptied.ValidationSuppressedCommandTextHashes);
            Assert.Empty(emptied.ValidationSuppressedCallerMethods);
            Assert.Empty(emptied.ValidationSuppressedParameterReasons);
            Assert.Empty(emptied.ValidationSuppressedCommandTextReasons);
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
            foreach (var reason in new[] { "UnknownReason", "", "MissingInCommandText, MixedAndOrWithoutParentheses" })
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
            foreach (var method in new[] { "Get", "MyApp.Repository.Get:MixedAndOrWithoutParentheses", "" })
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
            foreach (var reason in new[] { "UnknownReason", "", "1", "MissingInCommandText, MixedAndOrWithoutParentheses" })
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
    }
}
#endif
