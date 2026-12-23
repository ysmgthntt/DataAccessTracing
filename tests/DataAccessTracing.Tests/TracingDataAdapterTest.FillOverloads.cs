using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    // Fill / FillSchema のすべてのオーバーロードで、同じ動作になることを確認する。
    public partial class TracingDataAdapterTest
    {
        private static readonly Action<DbDataAdapter, DataSet>[] s_fillOverloads =
        [
            (adapter, dataSet) => adapter.Fill(dataSet),
            (adapter, dataSet) => adapter.Fill(dataSet, "Table"),
            (adapter, dataSet) => adapter.Fill(dataSet, 0, 1, "Table"),
            (adapter, dataSet) => adapter.Fill(dataSet.Tables[0]),
            (adapter, dataSet) => adapter.Fill(0, 1, dataSet.Tables[0]),
        ];

        private static readonly Action<DbDataAdapter, DataSet>[] s_fillSchemaOverloads =
        [
            (adapter, dataSet) => adapter.FillSchema(dataSet, SchemaType.Source),
            (adapter, dataSet) => adapter.FillSchema(dataSet, SchemaType.Source, "Table"),
            (adapter, dataSet) => adapter.FillSchema(dataSet.Tables[0], SchemaType.Source),
        ];

        // verify には、メソッド名と、そのオーバーロードを呼ぶ処理を渡す。
        private static void VerifyWithEachFillOverload(Action<string, Action<DbDataAdapter, DataSet>> verify)
        {
            foreach (var fill in s_fillOverloads)
                verify(nameof(DbDataAdapter.Fill), fill);
            foreach (var fillSchema in s_fillSchemaOverloads)
                verify(nameof(DbDataAdapter.FillSchema), fillSchema);
        }

        private static DataSet CreateDataSetToFill()
        {
            var dataSet = new DataSet();
            dataSet.Tables.Add("Table");
            return dataSet;
        }

        // Oracle と同じく、プロバイダーが Fill / FillSchema を override したアダプター。
        private sealed class DataAdapterWithFillOverrides : TestDataAdapter
        {
            public DataAdapterWithFillOverrides() => FillCommandBehavior = CommandBehavior.KeyInfo;

            public List<string> Calls { get; } = [];

            public override int Fill(DataSet dataSet)
            {
                Calls.Add("Fill(DataSet)");
                return base.Fill(dataSet);
            }

            protected override int Fill(DataSet dataSet, int startRecord, int maxRecords, string srcTable, IDbCommand command, CommandBehavior behavior)
            {
                Calls.Add($"Fill(DataSet, {startRecord}, {maxRecords}, {srcTable}, {command.GetType().Name}, {behavior})");
                return base.Fill(dataSet, startRecord, maxRecords, srcTable, command, behavior);
            }

            protected override int Fill(DataTable[] dataTables, int startRecord, int maxRecords, IDbCommand command, CommandBehavior behavior)
            {
                Calls.Add($"Fill(DataTable[], {startRecord}, {maxRecords}, {command.GetType().Name}, {behavior})");
                return base.Fill(dataTables, startRecord, maxRecords, command, behavior);
            }

            public override DataTable[] FillSchema(DataSet dataSet, SchemaType schemaType)
            {
                Calls.Add($"FillSchema(DataSet, {schemaType})");
                return base.FillSchema(dataSet, schemaType);
            }

            protected override DataTable[] FillSchema(DataSet dataSet, SchemaType schemaType, IDbCommand command, string srcTable, CommandBehavior behavior)
            {
                Calls.Add($"FillSchema(DataSet, {schemaType}, {command.GetType().Name}, {srcTable}, {behavior})");
                return base.FillSchema(dataSet, schemaType, command, srcTable, behavior);
            }

            protected override DataTable? FillSchema(DataTable dataTable, SchemaType schemaType, IDbCommand command, CommandBehavior behavior)
            {
                Calls.Add($"FillSchema(DataTable, {schemaType}, {command.GetType().Name}, {behavior})");
                return base.FillSchema(dataTable, schemaType, command, behavior);
            }
        }

        [Fact]
        public void FillCallsOverridesOfInnerAdapter()
        {
            // プロバイダーが override した処理が、ラッパーを通した場合も、通さない場合と同じ引数で行われる。
            var handler = new TestTraceHandler { CommandExecuting = _ => { }, CommandExecuted = _ => { }, DataReaderClosed = _ => { } };
            VerifyWithEachFillOverload((_, fill) =>
            {
                using DataTable source = CreateFillSource();
                using var connection = new TestConnection(true);
                using var command = new TestCommand { Connection = connection, ExecuteReaderDataTable = source };
                using var expected = new DataAdapterWithFillOverrides { SelectCommand = command };
                using var expectedDataSet = CreateDataSetToFill();
                fill(expected, expectedDataSet);

                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var tracingCommand = new TracingCommand(command, handler, tracingConnection);
                using var inner = new DataAdapterWithFillOverrides();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { SelectCommand = tracingCommand };
                using var dataSet = CreateDataSetToFill();
                fill(adapter, dataSet);

                Assert.NotEmpty(expected.Calls);
                Assert.Equal(expected.Calls, inner.Calls);
            });
        }

        [Fact]
        public void FillDoesNotReportUnusedObjects()
        {
            VerifyWithEachFillOverload((methodName, fill) =>
            {
                var unused = new List<DbObjectKind>();
                TestTraceHandler handler = CreateFillHandler(info => unused.Add(info.Kind));
                using DataTable source = CreateFillSource();
                using var connection = new TestConnection(true);
                using (var tracingConnection = new TracingConnection(connection, handler))
                using (var tracingCommand = new TracingCommand(new TestCommand { ExecuteReaderDataTable = source }, handler) { Connection = tracingConnection })
                using (var adapter = new TracingDataAdapter(new TestDataAdapter(), new TracingContext(handler)) { SelectCommand = tracingCommand })
                using (var dataSet = CreateDataSetToFill())
                {
                    fill(adapter, dataSet);
                    CheckFillResult(dataSet, schemaOnly: methodName == nameof(DbDataAdapter.FillSchema));
                }
                Assert.Empty(unused);
            });
        }

        [Fact]
        public void FillNotifiesSameEventsWithAllOverloads()
        {
            VerifyWithEachFillOverload((methodName, fill) =>
            {
                var events = new List<string>();
                var handler = new TestTraceHandler
                {
                    ConnectionOpened = _ => events.Add("Opened"),
                    ConnectionClosed = _ => events.Add("Closed"),
                    CommandExecuting = info =>
                    {
                        Assert.Equal(typeof(TracingDataAdapterTest), info.CallerMethod?.DeclaringType);
                        events.Add($"Executing {info.ExecutionMethodName}");
                    },
                    CommandExecuted = info => events.Add($"Executed {info.ExecutionMethodName}"),
                    // 利用者が作成した DataReader ではないため、クローズは通知しない。
                    DataReaderClosed = _ => events.Add("ReaderClosed"),
                };
                using DataTable source = CreateFillSource();
                using var connection = new TestConnection { ConnectionString = "test" };
                using var tracingConnection = new TracingConnection(connection, handler);
                using var command = new TestCommand { ExecuteReaderDataTable = source };
                using var tracingCommand = new TracingCommand(command, handler) { Connection = tracingConnection };
                using var inner = new TestDataAdapter();
                // 実行はコマンドのハンドラーに通知する。アダプターのハンドラーに通知すると、設定していないため例外になる。
                using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler())) { SelectCommand = tracingCommand };
                using var dataSet = CreateDataSetToFill();

                fill(adapter, dataSet);
                Assert.Equal(new[] { $"Executing {methodName}", "Opened", "Closed", $"Executed {methodName}" }, events);
            });
        }

        [Fact]
        public void FillAcceptsCommandNotDerivedFromDbCommand()
        {
            VerifyWithEachFillOverload((methodName, fill) =>
            {
                using DataTable source = CreateFillSource();
                using var connection = new TestConnection(true);
                using var command = new TestNonDbCommand(new TestCommand { Connection = connection, ExecuteReaderDataTable = source });
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler()));
                ((IDbDataAdapter)adapter).SelectCommand = command;
                using var dataSet = CreateDataSetToFill();

                fill(adapter, dataSet);
                CheckFillResult(dataSet, schemaOnly: methodName == nameof(DbDataAdapter.FillSchema));
            });
        }

        [Fact]
        public void FillReadsSpecifiedRange()
        {
            var handler = new TestTraceHandler { CommandExecuting = _ => { }, CommandExecuted = _ => { }, DataReaderClosed = _ => { } };
            using var source = new DataTable();
            source.Columns.Add("Value", typeof(string));
            source.Rows.Add("first");
            source.Rows.Add("second");
            source.Rows.Add("third");
            using var connection = new TestConnection(true);
            using var tracingConnection = CreateOpenTracingConnection(connection);
            using var command = new TestCommand { ExecuteReaderDataTable = source };
            using var tracingCommand = new TracingCommand(command, handler) { Connection = tracingConnection };
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { SelectCommand = tracingCommand };

            using var dataSet = new DataSet();
            Assert.Equal(1, adapter.Fill(dataSet, 1, 1, "Source"));
            DataTable filled = Assert.Single(dataSet.Tables.Cast<DataTable>());
            Assert.Equal("Source", filled.TableName);
            Assert.Equal("second", Assert.Single(filled.Rows.Cast<DataRow>())["Value"]);

            using var table = new DataTable();
            Assert.Equal(1, adapter.Fill(1, 1, table));
            Assert.Equal("second", Assert.Single(table.Rows.Cast<DataRow>())["Value"]);
        }

        [Fact]
        public void FillSchemaUsesSpecifiedSchemaTypeAndSourceTable()
        {
            var handler = new TestTraceHandler { CommandExecuting = _ => { }, CommandExecuted = _ => { }, DataReaderClosed = _ => { } };
            using DataTable source = CreateFillSource();
            using var connection = new TestConnection(true);
            using var tracingConnection = CreateOpenTracingConnection(connection);
            using var command = new TestCommand { ExecuteReaderDataTable = source };
            using var tracingCommand = new TracingCommand(command, handler) { Connection = tracingConnection };
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { SelectCommand = tracingCommand };
            adapter.TableMappings.Add("Source", "Mapped");

            // テーブル名の対応付けは、 SchemaType.Mapped の場合だけ使われる。
            using var mapped = new DataSet();
            DataTable mappedTable = Assert.Single(adapter.FillSchema(mapped, SchemaType.Mapped, "Source"));
            Assert.Same(mapped.Tables["Mapped"], mappedTable);

            using var unmapped = new DataSet();
            DataTable unmappedTable = Assert.Single(adapter.FillSchema(unmapped, SchemaType.Source, "Source"));
            Assert.Same(unmapped.Tables["Source"], unmappedTable);

            using var table = new DataTable();
            Assert.Same(table, adapter.FillSchema(table, SchemaType.Source));
            Assert.Equal("colTest", Assert.Single(table.Columns.Cast<DataColumn>()).ColumnName);
        }
    }
}
