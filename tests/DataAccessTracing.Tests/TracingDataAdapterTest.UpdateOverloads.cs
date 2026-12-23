using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    // Update のすべてのオーバーロードで、同じ動作になることを確認する。
    public partial class TracingDataAdapterTest
    {
        private static readonly Func<DbDataAdapter, DataSet, int>[] s_updateOverloads =
        [
            (adapter, dataSet) => adapter.Update(dataSet),
            (adapter, dataSet) => adapter.Update(dataSet, "Table"),
            (adapter, dataSet) => adapter.Update(dataSet.Tables[0]),
            (adapter, dataSet) => adapter.Update(dataSet.Tables[0].Select("", "", DataViewRowState.Added | DataViewRowState.ModifiedCurrent | DataViewRowState.Deleted)),
        ];

        private static void VerifyWithEachUpdateOverload(Action<Func<DbDataAdapter, DataSet, int>> verify)
        {
            foreach (var update in s_updateOverloads)
                verify(update);
        }

        private static DataSet CreateDataSet(params string[] addedValues)
        {
            var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));
            foreach (string value in addedValues)
                table.Rows.Add(value);
            return dataSet;
        }

        private static TracingConnection CreateOpenTracingConnection(TestConnection connection)
            => new(connection, new TestTraceHandler { ConnectionOpened = _ => { }, ConnectionClosed = _ => { } });

        private static TracingCommand CreateTracingCommand(TracingConnection connection, TracingContext context, int recordsAffected = 1)
#pragma warning disable CA2000
            => new(new TestCommand { ExecuteNonQueryResult = recordsAffected }, context, null) { Connection = connection };
#pragma warning restore CA2000

        // Oracle などと同じく、プロバイダーが Update を override したアダプター。
        private sealed class DataAdapterWithUpdateOverrides : TestDataAdapter
        {
            public List<string> Calls { get; } = [];

            public override int Update(DataSet dataSet)
            {
                Calls.Add("DataSet");
                return base.Update(dataSet);
            }

            protected override int Update(DataRow[] dataRows, DataTableMapping tableMapping)
            {
                Calls.Add("DataRow[]");
                return base.Update(dataRows, tableMapping);
            }
        }

        [Fact]
        public void UpdateCallsOverridesOfInnerAdapter()
        {
            // プロバイダーが override した処理が、ラッパーを通した場合も、通さない場合と同じように行われる。
            var handler = new TestTraceHandler { CommandExecuting = _ => { }, CommandExecuted = _ => { } };
            VerifyWithEachUpdateOverload(update =>
            {
                using var connection = new TestConnection(true);
                using var command = new TestCommand { Connection = connection, ExecuteNonQueryResult = 1 };
                using var expected = new DataAdapterWithUpdateOverrides { InsertCommand = command };
                using var expectedDataSet = CreateDataSet("first");
                Assert.Equal(1, update(expected, expectedDataSet));

                using var inner = new DataAdapterWithUpdateOverrides();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { InsertCommand = command };
                using var dataSet = CreateDataSet("first");
                Assert.Equal(1, update(adapter, dataSet));

                Assert.NotEmpty(expected.Calls);
                Assert.Equal(expected.Calls, inner.Calls);
            });
        }

        [Fact]
        public void UpdateNotifiesSameExecutionWithAllOverloads()
        {
            VerifyWithEachUpdateOverload(update =>
            {
                var executions = new List<string>();
                var handler = new TestTraceHandler
                {
                    CommandExecuting = _ => { },
                    CommandExecuted = info => executions.Add($"{info.ExecutionMethodName} {info.RecordsAffected}"),
                };
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var command = CreateTracingCommand(tracingConnection, new TracingContext(handler));
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler())) { InsertCommand = command };
                using var dataSet = CreateDataSet("first", "second");

                Assert.Equal(2, update(adapter, dataSet));
                Assert.Equal(new[] { "Update 1", "Update 1" }, executions);
            });
        }

        [Fact]
        public void UpdateDoesNotNotifyDataReader()
        {
            // UpdatedRowSource が Both の場合、基底の Update は ExecuteReader で実行し、更新件数が 0 の場合は DataReader を読まずに閉じる。
            // 利用者が作成した DataReader ではないため、クローズも未使用も通知しない。
            VerifyWithEachUpdateOverload(update =>
            {
                var unused = new List<DbObjectKind>();
                int closedCount = 0;
                var handler = new TestTraceHandler
                {
                    CommandExecuting = _ => { },
                    CommandExecuted = _ => { },
                    DataReaderClosed = _ => closedCount++,
                    UnusedObjectDetected = info => unused.Add(info.Kind),
                };
                using var returned = new DataTable();
                returned.Columns.Add("Value", typeof(string));
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var command = CreateTracingCommand(tracingConnection, new TracingContext(handler));
                command.UpdatedRowSource = UpdateRowSource.Both;
                ((TestCommand)command.GetInnerCommand()).ExecuteReaderDataTable = returned;
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { InsertCommand = command };
                using var dataSet = CreateDataSet("first");

                update(adapter, dataSet);
                Assert.Equal(0, closedCount);
                Assert.Empty(unused);
            });
        }

        [Fact]
        public void UpdateNotifiesConcurrencyViolationWithAllOverloads()
        {
            VerifyWithEachUpdateOverload(update =>
            {
                var events = new List<string>();
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var command = CreateTracingCommand(tracingConnection, new TracingContext(CreateRecordingHandler(events)), recordsAffected: 0);
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler())) { UpdateCommand = command };
                using var dataSet = CreateDataSet("first");
                dataSet.AcceptChanges();
                dataSet.Tables[0].Rows[0]["Value"] = "modified";

                Assert.Throws<DBConcurrencyException>(() => update(adapter, dataSet));
                Assert.Equal(new[] { "Executing", "Exception" }, events);
            });
        }

        // 除外する名前空間の設定によって呼び出し元が変わるようにするため、 OuterCaller → InnerCaller → Update の順に呼び出す。
        private static class OuterCaller
        {
            [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
            public static int Run(Func<int> update) => InnerCaller.Run(update);
        }

        private static class InnerCaller
        {
            [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
            public static int Run(Func<int> update) => update();
        }

        [Fact]
        public void UpdateResolvesCallerWithSettingsOfExecutedCommand()
        {
            // 1 回の Update で設定の異なるコマンドを実行する場合も、アダプターの設定ではなく、それぞれのコマンドの設定で呼び出し元を特定する。
            VerifyWithEachUpdateOverload(update =>
            {
                var callers = new List<string?>();
                var handler = new TestTraceHandler
                {
                    CommandExecuting = info => callers.Add(info.CallerMethod?.DeclaringType?.Name),
                    CommandExecuted = _ => { },
                };
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var insertCommand = CreateTracingCommand(tracingConnection, new TracingContext(handler));
                using var updateCommand = CreateTracingCommand(tracingConnection,
                    new TracingContext(handler, stackTraceExcludedNamespacePrefixes: ["System.", typeof(InnerCaller).FullName!]));
                using var deleteCommand = CreateTracingCommand(tracingConnection, new TracingContext(handler, isCallerMethodCaptureEnabled: false));
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(handler, isCallerMethodCaptureEnabled: false))
                {
                    InsertCommand = insertCommand,
                    UpdateCommand = updateCommand,
                    DeleteCommand = deleteCommand,
                };
                using var dataSet = CreateDataSet("first", "second");
                dataSet.AcceptChanges();
                var rows = dataSet.Tables[0].Rows;
                rows.Add("third");
                rows[0]["Value"] = "modified";
                rows[1].Delete();
                rows.Add("fourth");

                Assert.Equal(4, OuterCaller.Run(() => update(adapter, dataSet)));
                // DataTable.Select は並べ替えることがあるため、順序は確認しない。
                Assert.Equal(new[] { null, nameof(InnerCaller), nameof(InnerCaller), nameof(OuterCaller) },
                    callers.OrderBy(caller => caller, StringComparer.Ordinal).ToArray());
            });
        }

        [Fact]
        public void UpdateTracesUnwrappedCommandWithSettingsOfAdapter()
        {
            // ラッパーのないコマンドは、アダプターの設定で通知する。作成したメソッドは分からないため、 Update の呼び出し元とする。
            VerifyWithEachUpdateOverload(update =>
            {
                var executions = new List<CommandExecutionInfo>();
                var handler = new TestTraceHandler { CommandExecuting = executions.Add, CommandExecuted = _ => { } };
                using var connection = new TestConnection(true);
                using var command = new TestCommand { Connection = connection, ExecuteNonQueryResult = 1 };
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { InsertCommand = command };
                using var dataSet = CreateDataSet("first", "second");

                Assert.Equal(2, OuterCaller.Run(() => update(adapter, dataSet)));
                Assert.Equal(2, executions.Count);
                foreach (var info in executions)
                {
                    Assert.Equal(nameof(InnerCaller), info.CallerMethod?.DeclaringType?.Name);
                    Assert.Equal(info.CallerMethod, info.CommandInfo.CreationMethod);
                }
                Assert.Same(executions[0].CommandInfo, executions[1].CommandInfo);
            });
        }

        [Fact]
        public void UpdateNotifiesOnceWhenReplacedWithTracingCommand()
        {
            // RowUpdating でラッパーに差し替えた場合も、アダプターとラッパーの両方からではなく、ラッパーのハンドラーに 1 回だけ通知する。
            VerifyWithEachUpdateOverload(update =>
            {
                var adapterEvents = new List<string>();
                var commandEvents = new List<string>();
                var replacementEvents = new List<string>();
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var command = CreateTracingCommand(tracingConnection, new TracingContext(CreateRecordingHandler(commandEvents)));
                using var replacement = CreateTracingCommand(tracingConnection, new TracingContext(CreateRecordingHandler(replacementEvents)));
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(CreateRecordingHandler(adapterEvents))) { InsertCommand = command };
                adapter.RowUpdating += (_, e) => e.Command = replacement;
                using var dataSet = CreateDataSet("first");

                Assert.Equal(1, update(adapter, dataSet));
                Assert.Equal(new[] { "Executing", "Executed" }, replacementEvents);
                Assert.Empty(commandEvents);
                Assert.Empty(adapterEvents);
            });
        }

        [Fact]
        public void UpdateTracesNestedUpdateOfSameAdapter()
        {
            // イベントハンドラーから同じアダプターで入れ子に Update しても、内側と外側のどちらの行も 1 回ずつ通知する。
            VerifyWithEachUpdateOverload(update =>
            {
                var executions = new List<string>();
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var command = CreateTracingCommand(tracingConnection, new TracingContext(CreateRecordingHandler(executions)));
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler())) { InsertCommand = command };
                using var nestedDataSet = CreateDataSet("nested");
                bool isNested = false;
                adapter.RowUpdating += (_, _) =>
                {
                    if (isNested)
                        return;
                    isNested = true;
                    executions.Add("NestedBegin");
                    Assert.Equal(1, update(adapter, nestedDataSet));
                    executions.Add("NestedEnd");
                };
                using var dataSet = CreateDataSet("first", "second");

                Assert.Equal(2, update(adapter, dataSet));
                Assert.Equal(new[] { "NestedBegin", "Executing", "Executed", "NestedEnd", "Executing", "Executed", "Executing", "Executed" }, executions);
            });
        }

        // ---- Update の途中で、アダプターのコマンドや設定を変更した場合 ----
        // ラッパーを通さない場合と同じく、次の行から変更が反映される。

        // 最初の行の更新が確定した後に、 1 回だけ実行する。
        private static void RunAfterFirstRow(DataSet dataSet, Action action)
        {
            bool isExecuted = false;
            dataSet.Tables[0].RowChanged += (_, e) =>
            {
                if (isExecuted || e.Action != DataRowAction.Commit)
                    return;
                isExecuted = true;
                action();
            };
        }

        [Fact]
        public void UpdateUsesCommandAssignedDuringUpdate()
        {
            VerifyWithEachUpdateOverload(update =>
            {
                var executed = new List<string>();
                var traced = new List<string>();
                var handler = new TestTraceHandler { CommandExecuting = _ => { }, CommandExecuted = info => traced.Add(info.CommandText) };
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var first = CreateTracingCommand(tracingConnection, new TracingContext(handler));
                using var second = CreateTracingCommand(tracingConnection, new TracingContext(handler));
                first.CommandText = "first";
                second.CommandText = "second";
                ((TestCommand)first.GetInnerCommand()).ExecuteAction = () => executed.Add("first");
                ((TestCommand)second.GetInnerCommand()).ExecuteAction = () => executed.Add("second");
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler())) { InsertCommand = first };
                using var dataSet = CreateDataSet("1", "2", "3");
                RunAfterFirstRow(dataSet, () => adapter.InsertCommand = second);

                Assert.Equal(3, update(adapter, dataSet));
                Assert.Equal(new[] { "first", "second", "second" }, executed);
                Assert.Equal(executed, traced);
            });
        }

        [Fact]
        public void UpdateCapturesCallerForCommandAssignedDuringUpdate()
        {
            // 開始時はどの設定でも呼び出し元の取得が無効でも、途中で有効なコマンドに差し替えた場合は、その行から取得する。
            VerifyWithEachUpdateOverload(update =>
            {
                var callers = new List<string?>();
                var handler = new TestTraceHandler
                {
                    CommandExecuting = info => callers.Add(info.CallerMethod?.DeclaringType?.Name),
                    CommandExecuted = _ => { },
                };
                var disabledContext = new TracingContext(handler, isCallerMethodCaptureEnabled: false);
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var disabled = CreateTracingCommand(tracingConnection, disabledContext);
                using var enabled = CreateTracingCommand(tracingConnection, new TracingContext(handler));
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, disabledContext) { InsertCommand = disabled };
                using var dataSet = CreateDataSet("1", "2", "3");
                RunAfterFirstRow(dataSet, () => adapter.InsertCommand = enabled);

                Assert.Equal(3, OuterCaller.Run(() => update(adapter, dataSet)));
                Assert.Equal(new[] { null, nameof(InnerCaller), nameof(InnerCaller) }, callers);
            });
        }

        [Fact]
        public void UpdateUsesCommandRestoredAfterNestedUpdate()
        {
            VerifyWithEachUpdateOverload(update =>
            {
                var executed = new List<string>();
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                var context = new TracingContext(new TestTraceHandler { CommandExecuting = _ => { }, CommandExecuted = _ => { } });
                using var outer = CreateTracingCommand(tracingConnection, context);
                using var nested = CreateTracingCommand(tracingConnection, context);
                ((TestCommand)outer.GetInnerCommand()).ExecuteAction = () => executed.Add("outer");
                ((TestCommand)nested.GetInnerCommand()).ExecuteAction = () => executed.Add("nested");
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, context) { InsertCommand = outer };
                using var nestedDataSet = CreateDataSet("nested");
                using var dataSet = CreateDataSet("1", "2", "3");
                RunAfterFirstRow(dataSet, () =>
                {
                    adapter.InsertCommand = nested;
                    Assert.Equal(1, update(adapter, nestedDataSet));
                    adapter.InsertCommand = outer;
                });

                Assert.Equal(3, update(adapter, dataSet));
                Assert.Equal(new[] { "outer", "nested", "outer", "outer" }, executed);
            });
        }

        [Fact]
        public void NestedBatchUpdateIsNotTraced()
        {
            // バッチ更新はトレースの対象外のため、外側の Update がトレース中でも、入れ子のバッチ更新の行は通知しない。
            VerifyWithEachUpdateOverload(update =>
            {
                var events = new List<string>();
                var context = new TracingContext(CreateRecordingHandler(events));
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var command = CreateTracingCommand(tracingConnection, context);
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, context) { InsertCommand = command };
                using var dataSet = CreateDataSet("1", "2");
                RunAfterFirstRow(dataSet, () => UpdateNestedBatch(adapter, update, events));

                Assert.Equal(2, update(adapter, dataSet));
                Assert.Equal(new[] { "Executing", "Executed", "NestedBegin", "NestedEnd", "Executing", "Executed" }, events);
            });
        }

        [Fact]
        public void NestedBatchUpdateDuringExecutionDoesNotAffectOuterExecution()
        {
            // コマンドの実行中 (出力パラメーターの反映中など) に入れ子でバッチ更新しても、外側の行の終了を通知する。
            VerifyWithEachUpdateOverload(update =>
            {
                var events = new List<string>();
                var context = new TracingContext(CreateRecordingHandler(events));
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var command = CreateTracingCommand(tracingConnection, context);
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, context) { InsertCommand = command };
                using var dataSet = CreateDataSet("1", "2");
                bool isNestedExecuted = false;
                ((TestCommand)command.GetInnerCommand()).ExecuteAction = () =>
                {
                    if (isNestedExecuted)
                        return;
                    isNestedExecuted = true;
                    UpdateNestedBatch(adapter, update, events);
                };

                Assert.Equal(2, update(adapter, dataSet));
                Assert.Equal(new[] { "Executing", "NestedBegin", "NestedEnd", "Executed", "Executing", "Executed" }, events);
            });
        }

        private static void UpdateNestedBatch(TracingDataAdapter adapter, Func<DbDataAdapter, DataSet, int> update, List<string> events)
        {
            using var dataSet = CreateDataSet("nested1", "nested2");
            events.Add("NestedBegin");
            adapter.UpdateBatchSize = 2;
            Assert.Equal(2, update(adapter, dataSet));
            adapter.UpdateBatchSize = 1;
            events.Add("NestedEnd");
        }

        [Fact]
        public void CommandsAssignedDuringUpdateAreForwardedToInnerAdapter()
        {
            VerifyWithEachUpdateOverload(update =>
            {
                using var connection = new TestConnection(true);
                using var insert = new TestCommand { Connection = connection, ExecuteNonQueryResult = 1 };
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler { CommandExecuting = _ => { }, CommandExecuted = _ => { } })) { InsertCommand = insert };
                using var tracingConnection = CreateOpenTracingConnection(connection);
                var commands = Enumerable.Range(0, 4).Select(_ => CreateTracingCommand(tracingConnection, new TracingContext(new TestTraceHandler()))).ToArray();
                using var dataSet = CreateDataSet("1");
                RunAfterFirstRow(dataSet, () =>
                {
                    adapter.SelectCommand = commands[0];
                    adapter.InsertCommand = commands[1];
                    adapter.UpdateCommand = commands[2];
                    adapter.DeleteCommand = commands[3];
                });

                Assert.Equal(1, update(adapter, dataSet));
                Assert.Same(commands[0], adapter.SelectCommand);
                Assert.Same(commands[1], adapter.InsertCommand);
                Assert.Same(commands[2], adapter.UpdateCommand);
                Assert.Same(commands[3], adapter.DeleteCommand);
                Assert.Same(commands[0].GetInnerCommand(), inner.SelectCommand);
                Assert.Same(commands[1].GetInnerCommand(), inner.InsertCommand);
                Assert.Same(commands[2].GetInnerCommand(), inner.UpdateCommand);
                Assert.Same(commands[3].GetInnerCommand(), inner.DeleteCommand);
                foreach (var command in commands)
                    command.Dispose();
            });
        }

        [Fact]
        public void UpdateAcceptsCommandsNotDerivedFromDbCommand()
        {
            static void Verify(Func<DbDataAdapter, DataSet, int> update, DbDataAdapter inner)
            {
                int executionCount = 0;
                using var connection = new TestConnection(true);
                using var command = new TestNonDbCommand(new TestCommand { Connection = connection, ExecuteNonQueryResult = 1, ExecuteAction = () => executionCount++ });
                using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler()));
                IDbDataAdapter commands = adapter;
                commands.SelectCommand = commands.InsertCommand = commands.UpdateCommand = commands.DeleteCommand = command;
                using var dataSet = CreateDataSet("first", "second");

                Assert.Equal(2, update(adapter, dataSet));
                Assert.Equal(2, executionCount);
            }

            VerifyWithEachUpdateOverload(update =>
            {
                using var inner = new TestDataAdapter();
                Verify(update, inner);
                using var innerWithoutRowEvents = new TestDataAdapterWithoutRowEvents();
                Verify(update, innerWithoutRowEvents);
            });
        }

        [Fact]
        public void UpdateUsesCommandNotDerivedFromDbCommandAssignedDuringUpdate()
        {
            VerifyWithEachUpdateOverload(update =>
            {
                var executed = new List<string>();
                using var connection = new TestConnection(true);
                using var first = new TestCommand { Connection = connection, ExecuteNonQueryResult = 1, ExecuteAction = () => executed.Add("first") };
                using var second = new TestNonDbCommand(new TestCommand { Connection = connection, ExecuteNonQueryResult = 1, ExecuteAction = () => executed.Add("second") });
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler { CommandExecuting = _ => { }, CommandExecuted = _ => { } })) { InsertCommand = first };
                using var dataSet = CreateDataSet("1", "2");
                RunAfterFirstRow(dataSet, () =>
                {
                    IDbDataAdapter commands = adapter;
                    commands.SelectCommand = commands.InsertCommand = commands.UpdateCommand = commands.DeleteCommand = second;
                });

                Assert.Equal(2, update(adapter, dataSet));
                Assert.Equal(new[] { "first", "second" }, executed);
            });
        }

        [Fact]
        public void UpdateTracesUnwrappedCommandWhenSelectCommandIsNotDbCommand()
        {
            VerifyWithEachUpdateOverload(update =>
            {
                var events = new List<string>();
                using var connection = new TestConnection(true);
                using var select = new TestNonDbCommand(new TestCommand { Connection = connection });
                using var insert = new TestCommand { Connection = connection, ExecuteNonQueryResult = 1 };
                using var inner = new TestDataAdapter();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(CreateRecordingHandler(events))) { InsertCommand = insert };
                ((IDbDataAdapter)adapter).SelectCommand = select;
                using var dataSet = CreateDataSet("first");

                Assert.Equal(1, update(adapter, dataSet));
                Assert.Equal(new[] { "Executing", "Executed" }, events);
            });
        }

        [Fact]
        public void UpdateUsesContinueUpdateOnErrorRestoredAfterNestedUpdate()
        {
            // 入れ子の Update の間だけエラーを無視しても、外側の Update のエラーは無視しない。
            VerifyWithEachUpdateOverload(update =>
            {
                int executionCount = 0;
                using var connection = new TestConnection(true);
                using var command = new TestCommand { Connection = connection, ExecuteNonQueryResult = 1 };
                command.ExecuteAction = () =>
                {
                    // 1 件目は外側、 2 件目は入れ子、 3 件目は外側の 2 行目。
                    if (++executionCount == 3)
                        throw new InvalidOperationException("outer");
                };
                using var inner = new TestDataAdapter();
                var handler = new TestTraceHandler { CommandExecuting = _ => { }, CommandExecuted = _ => { }, CommandException = _ => { } };
                using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { InsertCommand = command };
                using var nestedDataSet = CreateDataSet("nested");
                using var dataSet = CreateDataSet("1", "2");
                RunAfterFirstRow(dataSet, () =>
                {
                    adapter.ContinueUpdateOnError = true;
                    Assert.Equal(1, update(adapter, nestedDataSet));
                    adapter.ContinueUpdateOnError = false;
                });

                Assert.Equal("outer", Assert.Throws<InvalidOperationException>(() => update(adapter, dataSet)).Message);
            });
        }

        [Fact]
        public void UpdateUsesAcceptChangesDuringUpdateChangedDuringUpdate()
        {
            VerifyWithEachUpdateOverload(update =>
            {
                using var connection = new TestConnection(true);
                using var command = new TestCommand { Connection = connection, ExecuteNonQueryResult = 1 };
                using var inner = new TestDataAdapter();
                var handler = new TestTraceHandler { CommandExecuting = _ => { }, CommandExecuted = _ => { } };
                using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { InsertCommand = command };
                using var dataSet = CreateDataSet("1", "2", "3");
                RunAfterFirstRow(dataSet, () => adapter.AcceptChangesDuringUpdate = false);

                Assert.Equal(3, update(adapter, dataSet));
                Assert.Equal(new[] { DataRowState.Unchanged, DataRowState.Added, DataRowState.Added },
                    dataSet.Tables[0].Rows.Cast<DataRow>().Select(row => row.RowState).ToArray());
            });
        }

        [Fact]
        public void CommandAssignedWithoutUpdateIsUnused()
        {
            // 内部のアダプターに渡すのは Update の間だけとし、設定しただけのコマンドを使用済みにしない。
            var unused = new List<DbObjectKind>();
            using (var connection = new TestConnection(true))
            using (var tracingConnection = CreateOpenTracingConnection(connection))
            using (var inner = new TestDataAdapter())
            using (var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler { UnusedObjectDetected = _ => { } })))
            using (var command = CreateTracingCommand(tracingConnection, new TracingContext(new TestTraceHandler { UnusedObjectDetected = info => unused.Add(info.Kind) })))
            {
                adapter.InsertCommand = command;
            }
            Assert.Equal(DbObjectKind.Command, Assert.Single(unused));
        }

        // ---- 内部のアダプターに RowUpdating / RowUpdated のイベントがない場合 ----

        [Fact]
        public void UpdateWithoutRowEventsIsTracedByCommand()
        {
            // ラッパーのコマンドを実行し、コマンドの設定で、コマンドから 1 回ずつ通知する。
            VerifyWithEachUpdateOverload(update =>
            {
                var executions = new List<string>();
                var adapterEvents = new List<string>();
                int executionCount = 0;
                int updatingCount = 0;
                var handler = new TestTraceHandler
                {
                    CommandExecuting = _ => { },
                    CommandExecuted = info => executions.Add($"{info.ExecutionMethodName} {info.CallerMethod?.DeclaringType?.Name}"),
                };
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var command = CreateTracingCommand(tracingConnection, new TracingContext(handler));
                ((TestCommand)command.GetInnerCommand()).ExecuteAction = () => executionCount++;
                using var inner = new TestDataAdapterWithoutRowEvents();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(CreateRecordingHandler(adapterEvents))) { InsertCommand = command };
                adapter.RowUpdating += (_, _) => updatingCount++;
                using var dataSet = CreateDataSet("first", "second");

                Assert.Equal(2, OuterCaller.Run(() => update(adapter, dataSet)));
                Assert.Equal(2, executionCount);
                Assert.Equal(2, updatingCount);
                Assert.Equal(new[] { "ExecuteNonQuery InnerCaller", "ExecuteNonQuery InnerCaller" }, executions);
                Assert.Empty(adapterEvents);
            });
        }

        [Fact]
        public void UpdateWithoutRowEventsTracesCommandGeneratedByCommandBuilder()
        {
            // 内部のビルダーは、アダプターのイベントがないとコマンドを自動生成できないため、ラッパーのビルダーが生成する。
            VerifyWithEachUpdateOverload(update =>
            {
                var commandTexts = new List<string>();
                var handler = new TestTraceHandler
                {
                    CommandExecuting = _ => { },
                    CommandExecuted = info =>
                    {
                        if (info.ExecutionMethodName == "ExecuteNonQuery")
                            commandTexts.Add(info.CommandText);
                    },
                    DataReaderClosed = _ => { },
                };
                using var schema = new DataTable("TestTable");
                schema.Columns.Add("Value", typeof(string));
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var selectCommand = CreateTracingCommand(tracingConnection, new TracingContext(handler));
                selectCommand.CommandText = "SELECT Value FROM TestTable";
                ((TestCommand)selectCommand.GetInnerCommand()).ExecuteReaderDataTable = schema;
                using var inner = new TestDataAdapterWithoutRowEvents();
                using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { SelectCommand = selectCommand };
                using var innerBuilder = new TestCommandBuilder();
                using var builder = new TracingCommandBuilder(innerBuilder, new TracingContext(handler)) { DataAdapter = adapter };
                adapter.RowUpdating += (_, e) =>
                    ((TestCommand)Assert.IsType<TracingCommand>(e.Command).GetInnerCommand()).ExecuteNonQueryResult = 1;
                using var dataSet = CreateDataSet("first");

                Assert.Equal(1, update(adapter, dataSet));
                Assert.StartsWith("INSERT INTO TestTable", Assert.Single(commandTexts));
            });
        }

        // RowUpdating のイベントだけがあり、バッチ更新に対応したアダプター。
        private sealed class BatchDataAdapterWithOnlyRowUpdating : DbDataAdapter
        {
            public List<string> BatchedCommandTexts { get; } = [];

            public event EventHandler<RowUpdatingEventArgs>? RowUpdating;

            protected override void OnRowUpdating(RowUpdatingEventArgs value) => RowUpdating?.Invoke(this, value);

            public override int UpdateBatchSize { get; set; } = 1;

            protected override void InitializeBatching() { }

            // プロバイダーと同じく、自身のコマンドしか受け付けない。
            protected override int AddToBatch(IDbCommand command)
            {
                BatchedCommandTexts.Add(((TestCommand)command).CommandText);
                return BatchedCommandTexts.Count - 1;
            }

            protected override int ExecuteBatch() => BatchedCommandTexts.Count;

            protected override bool GetBatchedRecordsAffected(int commandIdentifier, out int recordsAffected, out Exception? error)
            {
                recordsAffected = 1;
                error = null;
                return true;
            }

            protected override void ClearBatch() { }

            protected override void TerminateBatching() { }
        }

        // 実際のプロバイダーと同じく、アダプターの RowUpdating でコマンドを自動生成するビルダー。
        private sealed class RowUpdatingCommandBuilder : TestCommandBuilderBase
        {
            protected override void SetRowUpdatingHandler(DbDataAdapter adapter)
            {
                var target = (BatchDataAdapterWithOnlyRowUpdating)adapter;
                if (adapter == DataAdapter)
                    target.RowUpdating -= OnRowUpdating;
                else
                    target.RowUpdating += OnRowUpdating;
            }

            private void OnRowUpdating(object? sender, RowUpdatingEventArgs e) => RowUpdatingHandler(e);
        }

        [Fact]
        public void BatchUpdateWithoutRowUpdatedEventUsesCommandGeneratedByInnerCommandBuilder()
        {
            // バッチ更新は常に内部のアダプターで実行されるため、イベントがそろっていなくても、コマンドは内部のビルダーが生成する。
            VerifyWithEachUpdateOverload(update =>
            {
                using var schema = new DataTable("TestTable");
                schema.Columns.Add("Value", typeof(string));
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                var context = new TracingContext(new TestTraceHandler());
                using var selectCommand = CreateTracingCommand(tracingConnection, context);
                selectCommand.CommandText = "SELECT Value FROM TestTable";
                ((TestCommand)selectCommand.GetInnerCommand()).ExecuteReaderDataTable = schema;
                using var inner = new BatchDataAdapterWithOnlyRowUpdating();
                using var adapter = new TracingDataAdapter(inner, context) { SelectCommand = selectCommand, UpdateBatchSize = 2 };
                using var innerBuilder = new RowUpdatingCommandBuilder();
                using var builder = new TracingCommandBuilder(innerBuilder, context) { DataAdapter = adapter, SetAllValues = true };
                using var dataSet = CreateDataSet("first", "second");

                Assert.Equal(2, update(adapter, dataSet));
                Assert.Equal(2, inner.BatchedCommandTexts.Count);
                Assert.StartsWith("INSERT INTO TestTable", inner.BatchedCommandTexts[0]);
                Assert.True(innerBuilder.SetAllValues);
            });
        }

        [Fact]
        public void UpdateGeneratesCommandsAfterUpdateBatchSizeChangedDuringUpdate()
        {
            // バッチ更新にするかは Update の開始時に決まる。途中で UpdateBatchSize を変更しても、残りの行のコマンドは同じビルダーが生成する。
            VerifyWithEachUpdateOverload(update =>
            {
                int insertCount = 0;
                var context = new TracingContext(new TestTraceHandler
                {
                    CommandExecuting = _ => { },
                    CommandExecuted = info =>
                    {
                        if (info.ExecutionMethodName == "ExecuteNonQuery")
                            insertCount++;
                    },
                    DataReaderClosed = _ => { },
                });
                using var schema = new DataTable("TestTable");
                schema.Columns.Add("Value", typeof(string));
                using var connection = new TestConnection(true);
                using var tracingConnection = CreateOpenTracingConnection(connection);
                using var selectCommand = CreateTracingCommand(tracingConnection, context);
                selectCommand.CommandText = "SELECT Value FROM TestTable";
                ((TestCommand)selectCommand.GetInnerCommand()).ExecuteReaderDataTable = schema;
                using var inner = new BatchDataAdapterWithOnlyRowUpdating();
                using var adapter = new TracingDataAdapter(inner, context) { SelectCommand = selectCommand };
                using var innerBuilder = new RowUpdatingCommandBuilder();
                using var builder = new TracingCommandBuilder(innerBuilder, context) { DataAdapter = adapter };
                adapter.RowUpdating += (_, e) =>
                {
                    if (e.Command is TracingCommand command)
                        ((TestCommand)command.GetInnerCommand()).ExecuteNonQueryResult = 1;
                };
                using var dataSet = CreateDataSet("first", "second");
                RunAfterFirstRow(dataSet, () => adapter.UpdateBatchSize = 2);

                Assert.Equal(2, update(adapter, dataSet));
                Assert.Equal(2, insertCount);
                Assert.Empty(inner.BatchedCommandTexts);
            });
        }

        [Fact]
        public void UpdateDataSetWithoutRowEventsAndChangesIsUsed()
        {
            // 変更された行がなくても、アダプターと設定済みのコマンドは使用済みになる。
            Assert.Empty(GetUnusedObjectsAfterUpdate<TestDataAdapterWithoutRowEvents>((adapter, dataSet) => adapter.Update(dataSet)));
        }

        [Fact]
        public void UpdateMarksCommandsNotExecutedAsUsed()
        {
            // 追加された行しかない場合も、実行しなかったコマンドを含めて、設定済みのコマンドはすべて使用済みになる。
            VerifyWithEachUpdateOverload(update =>
            {
                Assert.Empty(GetUnusedObjectsAfterUpdate<TestDataAdapter>(update, "first"));
                Assert.Empty(GetUnusedObjectsAfterUpdate<TestDataAdapterWithoutRowEvents>(update, "first"));
            });
        }

        // 4 つのコマンドを設定して Update した後に、アダプターとコマンドを破棄し、未使用と通知されたものを返す。
        private static List<string> GetUnusedObjectsAfterUpdate<TInnerAdapter>(Func<DbDataAdapter, DataSet, int> update, params string[] addedValues)
            where TInnerAdapter : DbDataAdapter, new()
        {
            var unused = new List<string>();
            TracingContext CreateContext(string name) => new(new TestTraceHandler
            {
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                UnusedObjectDetected = _ => unused.Add(name),
            });
            using (var connection = new TestConnection(true))
            using (var tracingConnection = CreateOpenTracingConnection(connection))
            using (var select = CreateTracingCommand(tracingConnection, CreateContext("Select")))
            using (var insert = CreateTracingCommand(tracingConnection, CreateContext("Insert")))
            using (var updateCommand = CreateTracingCommand(tracingConnection, CreateContext("Update")))
            using (var delete = CreateTracingCommand(tracingConnection, CreateContext("Delete")))
            using (var inner = new TInnerAdapter())
            using (var adapter = new TracingDataAdapter(inner, CreateContext("Adapter")) { SelectCommand = select, InsertCommand = insert, UpdateCommand = updateCommand, DeleteCommand = delete })
            using (var dataSet = CreateDataSet(addedValues))
            {
                Assert.Equal(addedValues.Length, update(adapter, dataSet));
            }
            return unused;
        }
    }
}
