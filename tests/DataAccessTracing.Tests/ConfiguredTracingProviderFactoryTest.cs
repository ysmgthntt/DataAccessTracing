#if NETFRAMEWORK
using System.Data;
using System.Data.Common;
using System.Security;
using System.Security.Permissions;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class ConfiguredTracingProviderFactoryTest
    {
        private static readonly string s_configuredTypeName = typeof(ConfiguredTracingProviderFactory).AssemblyQualifiedName!;

        // DbProviderFactories.GetFactoryClasses と同じ形のテーブルを作る。
        private static DataTable CreateProviderTable()
        {
            var table = new DataTable(nameof(DbProviderFactories));
            table.Columns.Add("Name", typeof(string));
            table.Columns.Add("Description", typeof(string));
            table.Columns.Add("InvariantName", typeof(string));
            table.Columns.Add("AssemblyQualifiedName", typeof(string));
            table.Rows.Add("Inner", "Inner provider", "Test.Inner", typeof(TestProviderFactory).AssemblyQualifiedName);
            return table;
        }

        private static DbProviderFactory GetInnerFactory(string invariantName)
        {
            Assert.Equal("Test.Inner", invariantName);
            return TestProviderFactory.Instance;
        }

        private static DbProviderFactory Create(DataTable table, Func<string, DbProviderFactory> getFactory, bool isReplacementEnabled = true)
            => ConfiguredTracingProviderFactory.InstanceCreator.Create(table, getFactory, isReplacementEnabled);

        [Fact]
        public void Create_WrapsProviderSpecifiedByDescription()
        {
            var table = CreateProviderTable();
            table.Rows.Add("Configured", "Test.Inner", "Test.Configured", s_configuredTypeName);

            var factory = Create(table, GetInnerFactory);

            Assert.Same(TestProviderFactory.Instance, Assert.IsType<TracingProviderFactory>(factory).InnerFactory);
        }

        [Fact]
        public void Create_ReturnsTracingFactoryAsIs_WhenAlreadyReplaced()
        {
            var table = CreateProviderTable();
            table.Rows.Add("Configured", "Test.Inner", "Test.Configured", s_configuredTypeName);
            var replaced = TracingProviderFactory<TestProviderFactory>.Instance;

            var factory = Create(table, _ => replaced);

            Assert.Same(replaced, factory);
        }

        [Fact]
        public void Create_ReturnsInnerFactory_WhenReplacementIsDisabled()
        {
            var table = CreateProviderTable();
            table.Rows.Add("Configured", "Test.Inner", "Test.Configured", s_configuredTypeName);

            var factory = Create(table, GetInnerFactory, isReplacementEnabled: false);

            Assert.Same(TestProviderFactory.Instance, factory);
        }

        [Fact]
        public void Create_ValidatesEntry_WhenReplacementIsDisabled()
        {
            // 置き換えが無効でも、設定の誤りは例外になる。
            var table = CreateProviderTable();
            table.Rows.Add("Configured", "", "Test.Configured", s_configuredTypeName);

            Assert.Throws<InvalidOperationException>(() => Create(table, GetInnerFactory, isReplacementEnabled: false));
        }

        [Fact]
        public void Create_IgnoresRowsOfOtherAssemblyOrWithoutAssemblyName()
        {
            var table = CreateProviderTable();
            table.Rows.Add("NoAssembly", "Test.Inner", "Test.NoAssembly", typeof(ConfiguredTracingProviderFactory).FullName);
            table.Rows.Add("OtherAssembly", "Test.Inner", "Test.OtherAssembly", typeof(ConfiguredTracingProviderFactory).FullName + ", No.Such.Assembly");
            table.Rows.Add("Null", "Test.Inner", "Test.Null", DBNull.Value);
            table.Rows.Add("Configured", "Test.Inner", "Test.Configured", s_configuredTypeName);

            var factory = Create(table, GetInnerFactory);

            Assert.Same(TestProviderFactory.Instance, Assert.IsType<TracingProviderFactory>(factory).InnerFactory);
        }

        [Fact]
        public void Create_Throws_WhenNoEntryExists()
        {
            var exception = Assert.Throws<InvalidOperationException>(() => Create(CreateProviderTable(), GetInnerFactory));

            Assert.Equal("No DbProviderFactories entry with the type 'DataAccessTracing.ConfiguredTracingProviderFactory' was found.", exception.Message);
        }

        [Fact]
        public void Create_Throws_WhenMultipleEntriesExist()
        {
            var table = CreateProviderTable();
            table.Rows.Add("Configured1", "Test.Inner", "Test.Configured1", s_configuredTypeName);
            table.Rows.Add("Configured2", "Test.Inner", "Test.Configured2", s_configuredTypeName);

            var exception = Assert.Throws<InvalidOperationException>(() => Create(table, GetInnerFactory));

            Assert.Equal("Multiple DbProviderFactories entries with the type 'DataAccessTracing.ConfiguredTracingProviderFactory' were found: Configured1, Configured2", exception.Message);
        }

        [Fact]
        public void Create_Throws_WhenDescriptionIsEmpty()
        {
            foreach (var description in new object[] { DBNull.Value, "" })
            {
                var table = CreateProviderTable();
                table.Rows.Add("Configured", description, "Test.Configured", s_configuredTypeName);

                var exception = Assert.Throws<InvalidOperationException>(() => Create(table, GetInnerFactory));

                Assert.Equal("The description of the DbProviderFactories entry 'Configured' must be the invariant name of the provider to wrap.", exception.Message);
            }
        }

        [Fact]
        public void Create_Throws_WhenDescriptionRefersToItself()
        {
            var table = CreateProviderTable();
            table.Rows.Add("Configured", "test.configured", "Test.Configured", s_configuredTypeName);

            var exception = Assert.Throws<InvalidOperationException>(() => Create(table, GetInnerFactory));

            Assert.Equal("The description of the DbProviderFactories entry 'Configured' must not refer to the entry itself.", exception.Message);
        }

        [Fact]
        public void Create_WrapsException_WhenProviderCannotBeObtained()
        {
            var table = CreateProviderTable();
            table.Rows.Add("Configured", "No.Such.Provider", "Test.Configured", s_configuredTypeName);
            var inner = new ArgumentException("Unable to find the requested provider.");

            var exception = Assert.Throws<InvalidOperationException>(() => Create(table, _ => throw inner));

            Assert.Equal("Failed to get the provider 'No.Such.Provider' specified in the description of the DbProviderFactories entry 'Configured'.", exception.Message);
            Assert.Same(inner, exception.InnerException);
        }

        // ---- 委譲 ----

        // すべてのメンバーで、あらかじめ作成したオブジェクトを返すファクトリー。
        private sealed class FixedResultProviderFactory : DbProviderFactory
        {
            private sealed class TestDataSourceEnumerator : DbDataSourceEnumerator
            {
                public override DataTable GetDataSources() => new();
            }

            public readonly DbCommand Command = new TestCommand();
            public readonly DbCommandBuilder CommandBuilder = new TestCommandBuilder();
            public readonly DbConnection Connection = new TestConnection();
            public readonly DbConnectionStringBuilder ConnectionStringBuilder = new();
            public readonly DbDataAdapter DataAdapter = new TestDataAdapter();
            public readonly DbDataSourceEnumerator DataSourceEnumerator = new TestDataSourceEnumerator();
            public readonly DbParameter Parameter = new TestParameter();
            public readonly CodeAccessPermission Permission = new SecurityPermission(PermissionState.None);
            public PermissionState? PermissionStateArgument;

            public override bool CanCreateDataSourceEnumerator => true;
            public override DbCommand CreateCommand() => Command;
            public override DbCommandBuilder CreateCommandBuilder() => CommandBuilder;
            public override DbConnection CreateConnection() => Connection;
            public override DbConnectionStringBuilder CreateConnectionStringBuilder() => ConnectionStringBuilder;
            public override DbDataAdapter CreateDataAdapter() => DataAdapter;
            public override DbDataSourceEnumerator CreateDataSourceEnumerator() => DataSourceEnumerator;
            public override DbParameter CreateParameter() => Parameter;

            public override CodeAccessPermission CreatePermission(PermissionState state)
            {
                PermissionStateArgument = state;
                return Permission;
            }
        }

        [Fact]
        public void Members_AreDelegatedToTarget()
        {
            // .NET Framework では、インスタンスを作成すると型の初期化で Instance も作成され、 DefaultOptions が凍結されて置き換えのテストなどに影響するため、別の AppDomain で実行する。
            var result = RunInDomain("Test.Inner", static () =>
            {
                var target = new FixedResultProviderFactory();

                var factory = new ConfiguredTracingProviderFactory(target);

                var results = new[]
                {
                    ReferenceEquals(target, factory.Target),
                    factory.CanCreateDataSourceEnumerator,
                    ReferenceEquals(target.Command, factory.CreateCommand()),
                    ReferenceEquals(target.CommandBuilder, factory.CreateCommandBuilder()),
                    ReferenceEquals(target.Connection, factory.CreateConnection()),
                    ReferenceEquals(target.ConnectionStringBuilder, factory.CreateConnectionStringBuilder()),
                    ReferenceEquals(target.DataAdapter, factory.CreateDataAdapter()),
                    ReferenceEquals(target.DataSourceEnumerator, factory.CreateDataSourceEnumerator()),
                    ReferenceEquals(target.Parameter, factory.CreateParameter()),
                    ReferenceEquals(target.Permission, factory.CreatePermission(PermissionState.Unrestricted)),
                    target.PermissionStateArgument == PermissionState.Unrestricted,
                    factory.ToString().Contains(target.ToString()),
                };
                AppDomain.CurrentDomain.SetData(ResultKey, string.Join(",", results.Select(r => r.ToString()).ToArray()));
            });

            Assert.Equal(string.Join(",", Enumerable.Repeat("True", 12).ToArray()), result);
        }

        // ---- テストの App.config を使った確認 ----

        // App.config の Tests.ConfiguredInner に登録するラップ先。
        // TestProviderFactory は他のテストでも TracingProviderFactory<T> として作られ、置き換えテストの
        // 「置き換え時の既定値で作られる」前提が崩れるため、専用の型にする。
        private sealed class ConfiguredInnerProviderFactory : DbProviderFactory
        {
            public static readonly ConfiguredInnerProviderFactory Instance = new();

            public override DbConnection CreateConnection() => new TestConnection();

            public override DbCommand CreateCommand() => new TestCommand();
        }

        [Fact]
        public void Instance_IsReturnedByDbProviderFactories_FromAppConfig()
        {
            // Instance を作成すると DefaultOptions が凍結され、置き換えのテストなどに影響するため、テストの App.config を使う別の AppDomain で実行する。
            var result = TestHelper.RunInDomain(File.ReadAllText(AppDomain.CurrentDomain.SetupInformation.ConfigurationFile), static () =>
            {
                // App.config で Tests.ConfiguredTracing の description に、ラップ先の invariant name (Tests.ConfiguredInner) を指定している。
                var factory = DbProviderFactories.GetFactory("Tests.ConfiguredTracing");
                // 作成したオブジェクトがトレース用のラッパーになり、内側にラップ先のオブジェクトを持つ。
                using var connection = factory.CreateConnection()!;
                using var command = factory.CreateCommand()!;
                AppDomain.CurrentDomain.SetData(ResultKey, string.Join(",", new[]
                {
                    ReferenceEquals(factory, ConfiguredTracingProviderFactory.Instance).ToString(),
                    ReferenceEquals(factory, DbProviderFactories.GetFactory("Tests.ConfiguredTracing")).ToString(),
                    ((TracingProviderFactory)((ConfiguredTracingProviderFactory)factory).Target).InnerFactory.GetType().Name,
                    ((TracingConnection)connection).InnerConnection.GetType().Name,
                    ((TracingCommand)command).GetInnerCommand().GetType().Name,
                }));
            });

            Assert.Equal($"True,True,{nameof(ConfiguredInnerProviderFactory)},{nameof(TestConnection)},{nameof(TestCommand)}", result);
        }

        // ---- 別の構成ファイルを使った確認 ----
        // テストの App.config とは異なる構成や、作成に失敗する構成を確認する。Instance の初期化はやり直せないため、
        // 構成ファイルを指定した別の AppDomain で実行する。

        private const string ResultKey = TestHelper.DomainResultKey;

        private static string RunInDomain(string configuredDescription, CrossAppDomainDelegate callback, string dataAccessTracingSection = "")
            => TestHelper.RunInDomain($"""
                <?xml version="1.0" encoding="utf-8" ?>
                <configuration>
                  <configSections>
                    <section name="dataAccessTracing" type="DataAccessTracing.Configuration.DataAccessTracingSection, DataAccessTracing" />
                  </configSections>
                  {dataAccessTracingSection}
                  <system.data>
                    <DbProviderFactories>
                      <add name="Inner" invariant="Test.Inner" description="Inner provider"
                           type="{typeof(TestProviderFactory).AssemblyQualifiedName}" />
                      <add name="Configured" invariant="Test.Configured" description="{configuredDescription}"
                           type="{s_configuredTypeName}" />
                    </DbProviderFactories>
                  </system.data>
                </configuration>
                """, callback);

        [Fact]
        public void Instance_IsReturnedByDbProviderFactories()
        {
            var result = RunInDomain("Test.Inner", static () =>
            {
                var factory = DbProviderFactories.GetFactory("Test.Configured");
                var result = factory is ConfiguredTracingProviderFactory { Target: TracingProviderFactory tracing } && ReferenceEquals(factory, ConfiguredTracingProviderFactory.Instance)
                    ? tracing.InnerFactory.GetType().FullName
                    : "Unexpected factory: " + factory;
                AppDomain.CurrentDomain.SetData(ResultKey, result);
            });

            Assert.Equal(typeof(TestProviderFactory).FullName, result);
        }

        [Fact]
        public void Instance_FreezesDefaultOptions()
        {
            var result = RunInDomain("Test.Inner", static () =>
            {
                // 作成前は変更できる。
                DataAccessTrace.DefaultOptions.IsParameterValidationEnabled = true;
                _ = DbProviderFactories.GetFactory("Test.Configured");
                AppDomain.CurrentDomain.SetData(ResultKey, string.Join("\n", new[]
                {
                    DescribeException(() => DataAccessTrace.DefaultOptions.IsParameterValidationEnabled = false),
                    // DataAccessTrace のメンバーでは、呼び出したメンバー名を使う。
                    DescribeException(() => DataAccessTrace.IsParameterValidationEnabledDefault = false),
                    // ReplaceDbProviderFactoriesWithTracingProviders は、凍結とは別に置き換え済みかを判定するため、後から呼んでも置き換える。
                    DescribeException(DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders) + " " + DbProviderFactories.GetFactory("Test.Inner").GetType().Name,
                }));

                static string DescribeException(Action action)
                {
                    try
                    {
                        action();
                        return "No exception";
                    }
                    catch (Exception ex)
                    {
                        return ex.GetType().Name + ": " + ex.Message;
                    }
                }
            });

            const string suffix = " must be set before ConfiguredTracingProviderFactory is first used, such as by DbProviderFactories.GetFactory.";
            Assert.Equal($"InvalidOperationException: DefaultOptions.IsParameterValidationEnabled{suffix}\n"
                + $"InvalidOperationException: IsParameterValidationEnabledDefault{suffix}\n"
                + "No exception TracingProviderFactory`1", result);
        }

        [Fact]
        public void Instance_DelegatesToInnerFactory_WhenReplacementIsDisabled()
        {
            var result = RunInDomain("Test.Inner", static () =>
            {
                var factory = DbProviderFactories.GetFactory("Test.Configured");
                using var connection = factory.CreateConnection()!;
                // ReplaceDbProviderFactoriesWithTracingProviders も置き換えを行わない。
                DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders();
                AppDomain.CurrentDomain.SetData(ResultKey, string.Join(",", new[]
                {
                    ((ConfiguredTracingProviderFactory)factory).Target.GetType().Name,
                    connection.GetType().Name,
                    DbProviderFactories.GetFactory("Test.Inner").GetType().Name,
                    // 明示的に作成した TracingProviderFactory は、構成ファイルの設定の影響を受けない。
                    new TracingProviderFactory(TestProviderFactory.Instance).CreateConnection()!.GetType().Name,
                    // DefaultOptions を使わないため、凍結しない。
                    (DataAccessTrace.DefaultOptions.IsParameterValidationEnabled = true).ToString(),
                }));
            }, """<dataAccessTracing isDbProviderFactoriesReplacementEnabled="false" />""");

            Assert.Equal("TestProviderFactory,TestConnection,TestProviderFactory,TracingConnection,True", result);
        }

        [Fact]
        public void Instance_CannotBeWrappedByTracingProviderFactory()
        {
            string result = RunInDomain("Test.Inner", WrapConfiguredFactory);

            Assert.Equal(WrapRejectedResult, result);
        }

        [Fact]
        public void Instance_CannotBeWrappedByTracingProviderFactory_WhenReplacementIsDisabled()
        {
            // ラップ前のプロバイダーに委譲するため二重にトレースされることはないが、構成ファイルの設定によって結果が変わらないよう、有効な場合と同じく例外にする。
            string result = RunInDomain("Test.Inner", WrapConfiguredFactory, """<dataAccessTracing isDbProviderFactoriesReplacementEnabled="false" />""");

            Assert.Equal(WrapRejectedResult, result);
        }

        private const string WrapRejectedResult = "ArgumentException: innerFactory\nArgumentException: innerFactory\nArgumentException: innerFactory";

        // 構成ファイルのファクトリーを、 TracingProviderFactory の公開コンストラクターのそれぞれに渡した結果を報告する。
        private static void WrapConfiguredFactory()
        {
            DbProviderFactory factory = DbProviderFactories.GetFactory("Test.Configured");
            AppDomain.CurrentDomain.SetData(ResultKey, string.Join("\n", new[]
            {
                DescribeException(() => new TracingProviderFactory(factory)),
                DescribeException(() => new TracingProviderFactory(factory, new TestTraceHandler())),
                DescribeException(() => new TracingProviderFactory(factory, new DataAccessTracingOptions())),
            }));

            static string DescribeException(Func<TracingProviderFactory> create)
            {
                try
                {
                    return "No exception: " + create();
                }
                catch (ArgumentException ex)
                {
                    return ex.GetType().Name + ": " + ex.ParamName;
                }
            }
        }

        [Fact]
        public void Instance_ThrowsTypeInitializationException_WhenConfigurationIsInvalid()
        {
            var result = RunInDomain("No.Such.Provider", static () =>
            {
                var first = DescribeConfiguredFactoryException();
                // 型の初期化は再試行されず、同じ例外になる。
                var second = DescribeConfiguredFactoryException();
                // 失敗するのは ConfiguredTracingProviderFactory だけで、TracingProviderFactory は使える。
                var tracing = new TracingProviderFactory(DbProviderFactories.GetFactory("Test.Inner"));
                // 作成に失敗した場合は、凍結しない。
                string notFrozen = (DataAccessTrace.DefaultOptions.IsParameterValidationEnabled = true).ToString();
                AppDomain.CurrentDomain.SetData(ResultKey, string.Join("\n", new[] { first, second, tracing.InnerFactory.GetType().Name, notFrozen }));

                static string DescribeConfiguredFactoryException()
                {
                    try
                    {
                        return "No exception: " + DbProviderFactories.GetFactory("Test.Configured");
                    }
                    catch (Exception ex)
                    {
                        var chain = new List<string>();
                        for (var e = ex; e is not null; e = e.InnerException)
                            chain.Add(e.GetType().Name);
                        return string.Join(" -> ", chain.ToArray()) + ": " + ex.InnerException?.InnerException?.Message;
                    }
                }
            });

            // DbProviderFactories はリフレクションで Instance を取得するため、TargetInvocationException に包まれる。
            // 原因の InvalidOperationException の内側には、GetFactory が投げた例外がある。
            const string expected = "TargetInvocationException -> TypeInitializationException -> InvalidOperationException -> ArgumentException: "
                + "Failed to get the provider 'No.Such.Provider' specified in the description of the DbProviderFactories entry 'Configured'.";
            Assert.Equal(expected + "\n" + expected + "\n" + nameof(TestProviderFactory) + "\nTrue", result);
        }
    }
}
#endif
