using System.Data;
using System.Data.Common;
using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Formatting;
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
        public static string[]? GetDefaultOptionsNamespacePrefixes()
            => DataAccessTrace.DefaultOptions.GetPrivateFieldValue<string[]>("_namespacePrefixArray");

        // DefaultOptions が保持するマスキング (初期値、またはキーワードやマスキング設定の変更時に作り直したもの)。
        public static SensitiveParameterMasking GetDefaultOptionsSensitiveParameterMasking()
            => DataAccessTrace.DefaultOptions.GetPrivateFieldValue<SensitiveParameterMasking>("_sensitiveParameterMasking")!;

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
