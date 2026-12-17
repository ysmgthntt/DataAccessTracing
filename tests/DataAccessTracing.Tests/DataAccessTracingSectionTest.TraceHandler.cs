#if NETFRAMEWORK
using System.Configuration;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Tests
{
    public partial class DataAccessTracingSectionTest
    {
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

        // ---- DefaultDataAccessTraceHandler の初期値 ----

        [Fact]
        public void DefaultDataAccessTraceHandler_UsesConfigurationAsInitialValue()
        {
            var result = TestHelper.RunInDomain(CreateConfig("""
                <dataAccessTracing>
                  <defaultDataAccessTraceHandler throwOnValidationFailure="false" />
                </dataAccessTracing>
                """), static () =>
            {
                // コードで作成したインスタンス、派生クラス、DefaultOptions のハンドラーのすべてに反映する。
                var direct = new DefaultDataAccessTraceHandler();
                var derived = new DerivedDefaultTraceHandler();
                var defaultHandler = (DefaultDataAccessTraceHandler)DataAccessTrace.DefaultOptions.TraceHandler;
                AppDomain.CurrentDomain.SetData(TestHelper.DomainResultKey, string.Join(",", new[]
                {
                    direct.ThrowOnValidationFailure.ToString(),
                    derived.ThrowOnValidationFailure.ToString(),
                    defaultHandler.ThrowOnValidationFailure.ToString(),
                }));
            });

            Assert.Equal("False,False,False", result);
        }

        [Fact]
        public void DefaultDataAccessTraceHandler_IsOverriddenByTraceHandlerElement()
        {
            var result = TestHelper.RunInDomain(CreateConfig($"""
                <dataAccessTracing>
                  <defaultOptions>
                    <traceHandler type="{typeof(DefaultDataAccessTraceHandler).AssemblyQualifiedName}" throwOnValidationFailure="true" />
                  </defaultOptions>
                  <defaultDataAccessTraceHandler throwOnValidationFailure="false" />
                </dataAccessTracing>
                """), static () =>
            {
                // traceHandler 要素の値は、DefaultOptions のハンドラーだけに反映する。
                var defaultHandler = (DefaultDataAccessTraceHandler)DataAccessTrace.DefaultOptions.TraceHandler;
                var direct = new DefaultDataAccessTraceHandler();
                AppDomain.CurrentDomain.SetData(TestHelper.DomainResultKey, string.Join(",", new[]
                {
                    defaultHandler.ThrowOnValidationFailure.ToString(),
                    direct.ThrowOnValidationFailure.ToString(),
                }));
            });

            Assert.Equal("True,False", result);
        }

        [Fact]
        public void DefaultDataAccessTraceHandler_Throws_WhenConfigurationIsInvalid()
        {
            var result = TestHelper.RunInDomain(CreateConfig("""
                <dataAccessTracing>
                  <defaultDataAccessTraceHandler throwOnValidationFailure="yes" />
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
                    ThrowOnValidationFailure = false,
                };
                section.ApplyTo(handler);
                return handler;
            });
            Assert.False(preserved.ThrowOnValidationFailure);

            var explicitValues = LoadSection("""<dataAccessTracing><defaultDataAccessTraceHandler throwOnValidationFailure="true" /></dataAccessTracing>""", section =>
            {
                var handler = new DefaultDataAccessTraceHandler
                {
                    ThrowOnValidationFailure = false,
                };
                section.ApplyTo(handler);
                return handler;
            });
            Assert.True(explicitValues.ThrowOnValidationFailure);

            var invalidValue = Assert.Throws<ConfigurationErrorsException>(() => LoadSection("""
                <dataAccessTracing>
                  <defaultDataAccessTraceHandler throwOnValidationFailure="yes" />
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
