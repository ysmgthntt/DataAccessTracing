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

        // SelectCommand だけを設定したアダプターの Update で自動生成されたコマンドが、行ごとに通知されることを確認する。
        // Fill を実行していないアダプターでも生成できることを確認するため、更新する行は別のアダプターで取得する。
        // テストは並列に実行されるため、テストごとに違うテーブル名を渡す。
        public static void VerifyAutomaticUpdatesAreTraced(DbProviderFactory innerFactory, string connectionString, string tableName, bool useDataSet)
        {
            var executing = new List<(Guid Id, string Text, string? Caller)>();
            var executed = new List<(Guid Id, string Text, int RecordsAffected, ConnectionInfo? Connection, TransactionInfo? Transaction)>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info => executing.Add((info.ExecutionId, info.CommandText, info.CallerMethod?.Name)),
                CommandExecuted = info => executed.Add((info.ExecutionId, info.CommandText, info.RecordsAffected, info.ConnectionInfo, info.TransactionInfo)),
                DataReaderClosed = _ => { },
            };
            var factory = new TracingProviderFactory(innerFactory, traceHandler);
            using DbConnection connection = factory.CreateConnection()!;
            connection.ConnectionString = connectionString;
            connection.Open();
            // Npgsql 8 は一時テーブルの列を読み取り専用と判定し、正しい INSERT を生成できないため、通常のテーブルを使う。
            using (DbCommand setup = connection.CreateCommand())
            {
                setup.CommandText = $@"
                    CREATE TABLE {tableName} (Id INT PRIMARY KEY, Name VARCHAR(50));
                    INSERT INTO {tableName} (Id, Name)
                    VALUES (1, 'Original 1'), (2, 'Delete 1'), (3, 'Original 2'), (4, 'Delete 2');";
                setup.ExecuteNonQuery();
            }

            using DbCommand select = connection.CreateCommand();
            select.CommandText = $"SELECT Id, Name FROM {tableName} ORDER BY Id";
            using var dataSet = new DataSet();
            DataTable table = dataSet.Tables.Add("Table");
            using (DbDataAdapter fillAdapter = factory.CreateDataAdapter()!)
            {
                fillAdapter.SelectCommand = select;
                Assert.Equal(4, fillAdapter.Fill(table));
            }
            table.Rows[0]["Name"] = "Updated 1";
            table.Rows[1].Delete();
            table.Rows[2]["Name"] = "Updated 2";
            table.Rows[3].Delete();
            table.Rows.Add(5, "Inserted 1");
            table.Rows.Add(6, "Inserted 2");

            using DbDataAdapter adapter = factory.CreateDataAdapter()!;
            adapter.SelectCommand = select;
            // まとめて実行するバッチ更新はトレースの対象外のため、 1 行ずつ実行する (MySqlConnector の既定値は、すべての行をまとめて実行する 0)。
            adapter.UpdateBatchSize = 1;
            using DbCommandBuilder builder = factory.CreateCommandBuilder()!;
            builder.DataAdapter = adapter;
            executing.Clear();
            executed.Clear();
            Assert.Equal(6, useDataSet ? adapter.Update(dataSet) : adapter.Update(table));

            Assert.Equal(new[] { "UPDATE", "DELETE", "UPDATE", "DELETE", "INSERT", "INSERT" }, executing.Select(item => item.Text.Split(' ')[0]));
            Assert.Equal(6, executing.Select(item => item.Id).Distinct().Count());
            // プロバイダーのメソッドではなく、 Update の呼び出し元が通知される。
            Assert.All(executing, item => Assert.Equal(nameof(VerifyAutomaticUpdatesAreTraced), item.Caller));
            Assert.Equal(executing.Select(item => (item.Id, item.Text)), executed.Select(item => (item.Id, item.Text)));
            Assert.All(executed, item =>
            {
                Assert.Equal(1, item.RecordsAffected);
                Assert.Same(((TracingConnection)connection).Info, item.Connection);
                Assert.Null(item.Transaction);
            });

            using DbDataReader reader = select.ExecuteReader();
            var rows = new List<(int Id, string Name)>();
            while (reader.Read())
                rows.Add((reader.GetInt32(0), reader.GetString(1)));
            Assert.Equal(new[] { (1, "Updated 1"), (3, "Updated 2"), (5, "Inserted 1"), (6, "Inserted 2") }, rows);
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
