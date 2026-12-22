using System.Data;
using System.Data.Common;
using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Formatting;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    internal static class TestHelper
    {
        extension(object obj)
        {
            public TGet? GetPrivateFieldValue<TGet>(string fieldName)
            {
                var fi = obj.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
                Assert.NotNull(fi);
                return (TGet?)fi.GetValue(obj);
            }
        }

        extension(RepeatedQueryCounter counter)
        {
            public bool Increment(string key, int threshold, Func<long> getValueKey, out int count, out int distinctValueSetCount)
                => counter.Increment(key, threshold, getValueKey, static getValueKey => getValueKey(), out count, out distinctValueSetCount);
        }

        // ---- ライブラリの内部状態の操作 ----

        // ReplaceDbProviderFactoriesWithTracingProviders を呼び出し済みか。
        // 置換後は DefaultOptions を変更できないため、テストで一時的に置換前の状態に戻せるようにする。
        public static bool IsDbProviderFactoriesReplaced
        {
            get => (bool)GetReplacedField().GetValue(null)!;
            set => GetReplacedField().SetValue(null, value);
        }

        private static FieldInfo GetReplacedField()
        {
            var fi = typeof(DataAccessTrace).GetField("s_replaced", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(fi);
            return fi!;
        }

        // DefaultOptions が保持するプレフィックスの配列 (初期値、または StackTraceExcludedNamespacePrefixes の設定時にコピーした配列)。
        public static string[] GetDefaultOptionsNamespacePrefixes()
            => DataAccessTrace.DefaultOptions.GetNamespacePrefixes();

        // DefaultOptions が保持するマスキング (初期値、またはキーワードやマスキング設定の変更時に作り直したもの)。
        public static SensitiveParameterMasking GetDefaultOptionsSensitiveParameterMasking()
            => DataAccessTrace.DefaultOptions.GetSensitiveParameterMasking();

#if NETFRAMEWORK
        // ---- 構成ファイル ----

        // 別の AppDomain で実行したコールバックが、AppDomain.SetData で結果を設定するキー。
        public const string DomainResultKey = "Result";

        // 構成ファイルの内容を一時ファイルに書き込み、そのパスを渡して処理する。
        public static T UseTemporaryConfigFile<T>(string configXml, Func<string, T> action)
        {
            var configPath = Path.GetTempFileName();
            try
            {
                File.WriteAllText(configPath, configXml);
                return action(configPath);
            }
            finally
            {
                File.Delete(configPath);
            }
        }

        // 指定した構成ファイルを使う AppDomain でコールバックを実行し、DomainResultKey に設定された結果を返す。
        // DefaultOptions や ConfiguredTracingProviderFactory.Instance など、やり直せない静的な初期化を確認するために使う。
        public static string RunInDomain(string configXml, CrossAppDomainDelegate callback)
            => UseTemporaryConfigFile(configXml, configPath =>
            {
                var setup = new AppDomainSetup
                {
                    ApplicationBase = AppDomain.CurrentDomain.BaseDirectory,
                    ConfigurationFile = configPath,
                };
                // .NET Framework 3.5 (CLR 2.0) では既定で完全信頼にならず、internal の型のメンバーを
                // DbProviderFactories などからリフレクションで取得できないため、完全信頼を指定する。
                var domain = AppDomain.CreateDomain(nameof(RunInDomain), null, setup,
                    new System.Security.PermissionSet(System.Security.Permissions.PermissionState.Unrestricted));
                try
                {
                    domain.DoCallBack(callback);
                    return (string)domain.GetData(DomainResultKey);
                }
                finally
                {
                    AppDomain.Unload(domain);
                }
            });
#endif

        // ---- 実際の DB を使うテスト ----

        // パラメーターを渡して実行した結果と、展開後のコマンドテキストをパラメーターなしで実行した結果が同じであることを確認し、展開後のコマンドテキストを返す。
        // パラメーターの検証を有効にし、不正なパラメーターとして検出された場合は例外にする。
        public static string AssertExpandedCommandTextReturnsSameRow(DbProviderFactory innerFactory, string connectionString,
            string commandText, Action<DbCommand> addParameters)
        {
            string? expanded = null;
            var factory = CreateExpansionCapturingFactory(innerFactory, ParameterBindingMode.Named, text => expanded = text);
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = connectionString;
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = commandText;
            addParameters(command);
            var expected = ReadRow(command);
            Assert.NotNull(expanded);

            command.Parameters.Clear();
            command.CommandText = expanded!;
            Assert.Equal(expected, ReadRow(command));
            return expanded!;
        }

#if !NET35
        // Dapper などで query を実行した結果と、実行したコマンドの展開後のコマンドテキストを返す。
        // パラメーターの検証を有効にし、不正なパラメーターとして検出された場合は例外にする。
        public static (T Result, string Expanded) QueryWithExpandedCommandText<T>(DbProviderFactory innerFactory, string connectionString,
            ParameterBindingMode bindingMode, Func<DbConnection, T> query)
        {
            string? expanded = null;
            var factory = CreateExpansionCapturingFactory(innerFactory, bindingMode, text => expanded = text);
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = connectionString;
            connection.Open();
            var result = query(connection);
            Assert.NotNull(expanded);
            return (result, expanded!);
        }
#endif

        private static TracingProviderFactory CreateExpansionCapturingFactory(DbProviderFactory innerFactory, ParameterBindingMode bindingMode,
            Action<string> captureExpanded)
        {
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info => captureExpanded(info.GetParameterExpandedCommandText()),
                CommandExecuted = _ => { },
                DataReaderClosed = _ => { },
                InvalidParameterDetected = details => throw new InvalidParameterException(details),
            };
            return new TracingProviderFactory(innerFactory, new DataAccessTracingOptions
            {
                TraceHandler = handler,
                IsParameterValidationEnabled = true,
                ParameterBindingMode = bindingMode,
            });
        }

        public static void AddParameter(DbCommand command, string name, DbType dbType, object value)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.DbType = dbType;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        private static object[] ReadRow(DbCommand command)
        {
            using var reader = command.ExecuteReader();
            Assert.True(reader.Read());
            var values = new object[reader.FieldCount];
            reader.GetValues(values);
            return values;
        }
    }
}
