using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingDataAdapterTest
    {
        private static DataTable CreateFillSource()
        {
            var table = new DataTable();
            table.Columns.Add("colTest");
            table.Rows.Add("TestValue");
            return table;
        }

        private static DataTable CheckFillResult(DataSet dataSet, bool schemaOnly)
        {
            DataTable table = Assert.Single(dataSet.Tables.Cast<DataTable>());
            if (schemaOnly)
            {
                Assert.Empty(table.Rows);
                DataColumn column = Assert.Single(table.Columns.Cast<DataColumn>());
                Assert.Equal("colTest", column.ColumnName);
            }
            else
            {
                DataRow row = Assert.Single(table.Rows.Cast<DataRow>());
                Assert.Equal("TestValue", row["colTest"]);
            }
            return table;
        }

        private static TestTraceHandler CreateFillHandler(Action<DbObjectInfo> onUnused) => new()
        {
            ConnectionOpened = _ => { },
            ConnectionClosed = _ => { },
            BeginTransaction = _ => { },
            CommandExecuting = _ => { },
            CommandExecuted = _ => { },
            DataReaderClosed = _ => { },
            UnusedObjectDetected = onUnused,
        };

        [Fact]
        public void FillAndFillSchema()
        {
            var duration = TimeSpan.FromMilliseconds(200);
            var stopwatch = new TestStopwatch();
            int executingCount = 0, executedCount = 0, unusedCount = 0;
            Guid executionId = default, connectionId = default;
            string? executionMethodName = null;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) =>
                {
                    connectionId = info.ConnectionId;
                },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (info) =>
                {
                    Assert.Equal(connectionId, info.ConnectionInfo?.ConnectionId);
                    Assert.Equal(nameof(TracingDataAdapterTest), info.CallerMethod?.DeclaringType?.Name);
                    Assert.Equal(nameof(FillAndFillSchema), info.CallerMethod?.Name);
                    Assert.Equal(executionMethodName, info.ExecutionMethodName);
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    executionId = info.ExecutionId;
                    executingCount++;
                },
                CommandExecuted = (info) =>
                {
                    Assert.Equal(executionId, info.ExecutionId);
                    Assert.Equal(connectionId, info.ConnectionInfo?.ConnectionId);
                    Assert.Equal(executionMethodName, info.ExecutionMethodName);

                    Assert.Equal(duration, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    Assert.Equal(0, info.RecordsAffected);
                    Assert.Null(info.Exception);

                    executedCount++;
                },
                DataReaderClosed = (_) => { },
                UnusedObjectDetected = (info) =>
                {
                    unusedCount++;
                },
            };
            for (int i = 0; i < 2; i++)
            {
                stopwatch = new TestStopwatch();
                using (var c = new TestConnection())
                using (var tracingConnection = new TracingConnection(c, traceHandler))
                using (var cmd = new TestCommand())
                using (var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection, () => stopwatch))
                using (var da = new TestDataAdapter())
                using (var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler)))
                {
                    tracingConnection.ConnectionString = "test";
                    tracingConnection.Open();
                    using var trans = tracingConnection.BeginTransaction();
                    tracingCommand.Connection = tracingConnection;
                    tracingCommand.Transaction = trans;

                    using DataTable source = CreateFillSource();
                    cmd.ExecuteAction = () => stopwatch.Advance(duration);
                    cmd.ExecuteReaderDataTable = source;
                    tracingDataAdapter.SelectCommand = tracingCommand;

                    using var ds = new DataSet();
                    Assert.Equal(i, executingCount);
                    Assert.Equal(i, executedCount);
                    if (i == 0)
                    {
                        executionMethodName = "Fill";
                        tracingDataAdapter.Fill(ds);
                    }
                    else
                    {
                        executionMethodName = "FillSchema";
                        tracingDataAdapter.FillSchema(ds, SchemaType.Source);
                    }
                    Assert.Equal(i + 1, executingCount);
                    Assert.Equal(i + 1, executedCount);

                    CheckFillResult(ds, schemaOnly: i != 0);
                }
            }
            Assert.Equal(0, unusedCount);
        }

        [Fact]
        public void FillAndFillSchemaUsingInnerCommand()
        {
            int executingCount = 0, executedCount = 0, unusedCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (info) =>
                {
                    executingCount++;
                },
                CommandExecuted = (info) =>
                {
                    executedCount++;
                },
                DataReaderClosed = (_) => { },
                UnusedObjectDetected = (info) =>
                {
                    unusedCount++;
                },
            };
            for (int i = 0; i < 2; i++)
            {
                using (var c = new TestConnection())
                using (var tracingConnection = new TracingConnection(c, traceHandler))
                using (var cmd = new TestCommand())
                using (var da = new TestDataAdapter())
                using (var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler)))
                {
                    tracingConnection.ConnectionString = "test";
                    tracingConnection.Open();
                    using var trans = tracingConnection.BeginTransaction();
                    cmd.Connection = tracingConnection.InnerConnection;
                    cmd.Transaction = ((TracingTransaction)trans).InnerTransaction;

                    using DataTable source = CreateFillSource();
                    cmd.ExecuteReaderDataTable = source;
                    tracingDataAdapter.SelectCommand = cmd;

                    using var ds = new DataSet();
                    Assert.Equal(0, executingCount);
                    Assert.Equal(0, executedCount);
                    if (i == 0)
                        tracingDataAdapter.Fill(ds);
                    else
                        tracingDataAdapter.FillSchema(ds, SchemaType.Source);
                    Assert.Equal(0, executingCount);
                    Assert.Equal(0, executedCount);

                    CheckFillResult(ds, schemaOnly: i != 0);
                }
                // TracingConnection, TracingTransaction
                Assert.Equal((i + 1) * 2, unusedCount);
            }
        }

        [Fact]
        public void FillAndFillSchemaException()
        {
            var duration = TimeSpan.FromMilliseconds(400);
            var stopwatch = new TestStopwatch();
            int executingCount = 0, executedCount = 0, exceptionCount = 0, unusedCount = 0;
            Guid executionId = default, connectionId = default;
            Exception? exception = null;
            string? executionMethodName = null;
            CommandExecutionInfo? executionInfo = null;
            void CheckCommandExecutionInfoIsDisposed()
            {
                Assert.Null(executionInfo!.Exception);
                var parameterCollection = executionInfo.GetPrivateFieldValue<object>("_parameterCollection");
                Assert.Null(parameterCollection);
            }
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) =>
                {
                    connectionId = info.ConnectionId;
                },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (info) =>
                {
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    executionId = info.ExecutionId;
                    executingCount++;
                },
                CommandExecuted = (info) =>
                {
                    executedCount++;
                },
                CommandException = (info) =>
                {
                    Assert.Equal(executionId, info.ExecutionId);
                    Assert.Equal(connectionId, info.ConnectionInfo?.ConnectionId);
                    Assert.Equal(executionMethodName, info.ExecutionMethodName);

                    Assert.Equal(duration, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    Assert.Equal(0, info.RecordsAffected);

                    Assert.Equal(exception, info.Exception);
                    executionInfo = info;

                    exceptionCount++;
                },
                DataReaderClosed = (_) => { },
                UnusedObjectDetected = (info) =>
                {
                    unusedCount++;
                },
            };
            for (int i = 0; i < 2; i++)
            {
                stopwatch = new TestStopwatch();
                using (var c = new TestConnection())
                using (var tracingConnection = new TracingConnection(c, traceHandler))
                using (var cmd = new TestCommand())
                using (var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection, () => stopwatch))
                using (var da = new TestDataAdapter())
                using (var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler)))
                {
                    tracingConnection.ConnectionString = "test";
                    tracingConnection.Open();
                    using var trans = tracingConnection.BeginTransaction();
                    tracingCommand.Connection = tracingConnection;
                    tracingCommand.Transaction = trans;

                    cmd.ExecuteAction = () => stopwatch.Advance(duration);
                    cmd.ThrowException = exception = new Exception();
                    tracingDataAdapter.SelectCommand = tracingCommand;

                    using var ds = new DataSet();
                    Assert.Equal(i, executingCount);
                    Assert.Equal(0, executedCount);
                    Assert.Equal(i, exceptionCount);
                    if (i == 0)
                    {
                        executionMethodName = "Fill";
                        Assert.Throws<Exception>(() => tracingDataAdapter.Fill(ds));
                    }
                    else
                    {
                        executionMethodName = "FillSchema";
                        Assert.Throws<Exception>(() => tracingDataAdapter.FillSchema(ds, SchemaType.Source));
                    }
                    Assert.Equal(i + 1, executingCount);
                    Assert.Equal(0, executedCount);
                    Assert.Equal(i + 1, exceptionCount);
                    CheckCommandExecutionInfoIsDisposed();

                    Assert.Empty(ds.Tables);
                }
            }
            Assert.Equal(0, unusedCount);
        }

        [Fact]
        public void FillAndFillSchemaCopyTableMappings()
        {
            int unusedCount = 0;
            TestTraceHandler traceHandler = CreateFillHandler(_ => unusedCount++);
            for (int i = 0; i < 2; i++)
            {
                using (var c = new TestConnection())
                using (var tracingConnection = new TracingConnection(c, traceHandler))
                using (var cmd = new TestCommand())
                using (var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection))
                using (var da = new TestDataAdapter())
                using (var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler)))
                {
                    tracingConnection.ConnectionString = "test";
                    tracingConnection.Open();
                    using var trans = tracingConnection.BeginTransaction();
                    tracingCommand.Connection = tracingConnection;
                    tracingCommand.Transaction = trans;

                    using DataTable source = CreateFillSource();
                    cmd.ExecuteReaderDataTable = source;
                    tracingDataAdapter.SelectCommand = tracingCommand;
                    tracingDataAdapter.TableMappings.Add("Table", "ResultTable");

                    using var ds = new DataSet();
                    Assert.Empty(da.TableMappings);
                    if (i == 0)
                        tracingDataAdapter.Fill(ds);
                    else
                        tracingDataAdapter.FillSchema(ds, SchemaType.Mapped);
                    Assert.Single(da.TableMappings);

                    DataTable result = CheckFillResult(ds, schemaOnly: i != 0);
                    Assert.Equal("ResultTable", result.TableName);
                }
            }
            Assert.Equal(0, unusedCount);
        }

        [Fact]
        public void FillErrorContinuesAndUnsubscribes()
        {
            using var connection = new TestConnection(true);
            using var source = new DataTable();
            source.Columns.Add("Value", typeof(string));
            source.Rows.Add("invalid");
            source.Rows.Add("42");
            int executedCount = 0, exceptionCount = 0;
            var traceHandler = new TestTraceHandler
            {
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => executedCount++,
                CommandException = (_) => exceptionCount++,
            };
            using var command = new TestCommand { Connection = connection, ExecuteReaderDataTable = source };
            using var tracingCommand = new TracingCommand(command, traceHandler);
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(traceHandler)) { SelectCommand = tracingCommand };
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(int));
            int errorCount = 0;
            void HandleFillError(object? sender, FillErrorEventArgs e)
            {
                Assert.Same(adapter, sender);
                Assert.Same(table, e.DataTable);
                Assert.Equal("invalid", e.Values[0]);
                Assert.NotNull(e.Errors);
                errorCount++;
                e.Continue = true;
            }

            adapter.FillError += HandleFillError;
            Assert.Equal(1, adapter.Fill(dataSet));
            Assert.Equal(1, errorCount);
            Assert.Equal(42, table.Rows[0]["Value"]);
            Assert.Equal(1, executedCount);
            Assert.Equal(0, exceptionCount);

            adapter.FillError -= HandleFillError;
            Assert.Throws<ArgumentException>(() => adapter.Fill(dataSet));
            Assert.Equal(1, errorCount);
            Assert.Equal(1, executedCount);
            Assert.Equal(1, exceptionCount);
        }

        [Fact]
        public void FillErrorCanReplaceException()
        {
            using var connection = new TestConnection(true);
            using var source = new DataTable();
            source.Columns.Add("Value", typeof(string));
            source.Rows.Add("invalid");
            using var command = new TestCommand { Connection = connection, ExecuteReaderDataTable = source };
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler())) { SelectCommand = command };
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(int));
            var replacement = new InvalidOperationException("replacement");
            adapter.FillError += (sender, e) =>
            {
                Assert.Same(adapter, sender);
                Assert.Same(table, e.DataTable);
                Assert.Equal("invalid", e.Values[0]);
                e.Errors = replacement;
            };

            Assert.Same(replacement, Assert.Throws<InvalidOperationException>(() => adapter.Fill(dataSet)));
            Assert.Empty(table.Rows);
        }

        [Fact]
        public void FillErrorForDataTableIsRaisedOnce()
        {
            using var connection = new TestConnection(true);
            using var source = new DataTable();
            source.Columns.Add("Value", typeof(string));
            source.Rows.Add("invalid");
            source.Rows.Add("42");
            using var command = new TestCommand { Connection = connection, ExecuteReaderDataTable = source };
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler())) { SelectCommand = command };
            using var table = new DataTable("Table");
            table.Columns.Add("Value", typeof(int));
            int errorCount = 0;
            adapter.FillError += (sender, e) =>
            {
                Assert.Same(adapter, sender);
                Assert.Same(table, e.DataTable);
                errorCount++;
                e.Continue = true;
            };

            Assert.Equal(1, adapter.Fill(table));
            Assert.Equal(1, errorCount);
            Assert.Equal(42, table.Rows[0]["Value"]);
        }

        [Fact]
        public void FillCopiesSettingsAndPreservesUnsetFillLoadOption()
        {
            using var connection = new TestConnection(true);
            using var source = new DataTable();
            source.Columns.Add("Value", typeof(string));
            source.Rows.Add("first");
            using var command = new TestCommand { Connection = connection, ExecuteReaderDataTable = source };
            using var inner = new TestDataAdapter { FillLoadOption = LoadOption.Upsert };
            using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler()))
            {
                SelectCommand = command,
                AcceptChangesDuringFill = false,
                MissingMappingAction = MissingMappingAction.Passthrough,
                MissingSchemaAction = MissingSchemaAction.Add,
            };
            using var dataSet = new DataSet();

            Assert.False(adapter.ShouldSerializeFillLoadOption());
            Assert.True(adapter.ShouldSerializeAcceptChangesDuringFill());
            Assert.Equal(1, adapter.Fill(dataSet));
            Assert.False(inner.ShouldSerializeFillLoadOption());
            Assert.Equal(DataRowState.Added, dataSet.Tables[0].Rows[0].RowState);

            adapter.FillLoadOption = LoadOption.OverwriteChanges;
            Assert.True(adapter.ShouldSerializeFillLoadOption());
            Assert.False(adapter.ShouldSerializeAcceptChangesDuringFill());
            using var second = new DataSet();
            Assert.Equal(1, adapter.Fill(second));
            Assert.True(inner.ShouldSerializeFillLoadOption());
            Assert.Equal(LoadOption.OverwriteChanges, inner.FillLoadOption);
            Assert.Equal(DataRowState.Unchanged, second.Tables[0].Rows[0].RowState);

            adapter.ResetFillLoadOption();
            using var third = new DataSet();
            Assert.False(adapter.ShouldSerializeFillLoadOption());
            Assert.Equal(1, adapter.Fill(third));
            Assert.False(inner.ShouldSerializeFillLoadOption());
            Assert.Equal(DataRowState.Added, third.Tables[0].Rows[0].RowState);
        }

        [Fact]
        public void FillCopiesMissingSchemaAndMappingActions()
        {
            using var connection = new TestConnection(true);
            using var source = new DataTable();
            source.Columns.Add("Value", typeof(string));
            source.Rows.Add("first");
            using var command = new TestCommand { Connection = connection, ExecuteReaderDataTable = source };
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler())) { SelectCommand = command };
            using var dataSet = new DataSet();

            adapter.MissingMappingAction = MissingMappingAction.Error;
            Assert.Throws<InvalidOperationException>(() => adapter.Fill(dataSet));
            Assert.Equal(MissingMappingAction.Error, inner.MissingMappingAction);

            adapter.MissingMappingAction = MissingMappingAction.Passthrough;
            adapter.MissingSchemaAction = MissingSchemaAction.Error;
            Assert.Throws<InvalidOperationException>(() => adapter.Fill(dataSet));
            Assert.Equal(MissingMappingAction.Passthrough, inner.MissingMappingAction);
            Assert.Equal(MissingSchemaAction.Error, inner.MissingSchemaAction);

            adapter.MissingSchemaAction = MissingSchemaAction.Add;
            Assert.Equal(1, adapter.Fill(dataSet));
            Assert.Equal("first", dataSet.Tables[0].Rows[0]["Value"]);
        }

        [Fact]
        public void FillSchemaCopiesSettings()
        {
            using var connection = new TestConnection(true);
            using var source = new DataTable();
            source.Columns.Add("Value", typeof(string));
            using var command = new TestCommand { Connection = connection, ExecuteReaderDataTable = source };
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler()))
            {
                SelectCommand = command,
                MissingMappingAction = MissingMappingAction.Error,
                MissingSchemaAction = MissingSchemaAction.Error,
                AcceptChangesDuringFill = false,
                FillLoadOption = LoadOption.Upsert,
            };
            using var dataSet = new DataSet();

            Assert.Throws<InvalidOperationException>(() => adapter.FillSchema(dataSet, SchemaType.Mapped));
            Assert.Equal(MissingMappingAction.Error, inner.MissingMappingAction);
            Assert.Equal(MissingSchemaAction.Error, inner.MissingSchemaAction);
            Assert.False(inner.AcceptChangesDuringFill);
            Assert.Equal(LoadOption.Upsert, inner.FillLoadOption);
        }

        [Fact]
        public void FillSchemaForDataTableAndSourceTable()
        {
            int unusedCount = 0;
            TestTraceHandler traceHandler = CreateFillHandler(_ => unusedCount++);
            for (int i = 0; i < 2; i++)
            {
                using (var c = new TestConnection())
                using (var tracingConnection = new TracingConnection(c, traceHandler))
                using (var cmd = new TestCommand())
                using (var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection))
                using (var da = new TestDataAdapter())
                using (var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler)))
                {
                    tracingConnection.ConnectionString = "test";
                    tracingConnection.Open();
                    using var trans = tracingConnection.BeginTransaction();
                    tracingCommand.Connection = tracingConnection;
                    tracingCommand.Transaction = trans;

                    using DataTable source = CreateFillSource();
                    cmd.ExecuteReaderDataTable = source;
                    tracingDataAdapter.SelectCommand = tracingCommand;

                    using var ds = new DataSet();
                    if (i == 0)
                    {
                        var dtResult = new DataTable();
                        ds.Tables.Add(dtResult);
                        tracingDataAdapter.FillSchema(dtResult, SchemaType.Source);
                    }
                    else
                    {
                        tracingDataAdapter.FillSchema(ds, SchemaType.Source, "Table");
                    }

                    CheckFillResult(ds, schemaOnly: true);
                }
            }
            Assert.Equal(0, unusedCount);
        }

        [Fact]
        public void GetFillParametersReturnsParametersOfCurrentSelectCommand()
        {
            using var connection = new TestConnection();
            connection.ConnectionString = "test";
            connection.Open();
            using var filledCommand = new TestCommand { Connection = connection, ExecuteReaderDataTable = new DataTable() };
            filledCommand.Parameters.Add(new TestParameter { ParameterName = "@filled" });
            using var innerCommand = new TestCommand();
            var parameter = new TestParameter { ParameterName = "@current" };
            innerCommand.Parameters.Add(parameter);
            using var tracingCommand = new TracingCommand(innerCommand, new TestTraceHandler());
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler()));

            // Fill で内部のアダプターに渡したコマンドではなく、現在の SelectCommand のパラメーターを返すこと。
            adapter.SelectCommand = filledCommand;
            using var ds = new DataSet();
            adapter.Fill(ds);
            adapter.SelectCommand = tracingCommand;
            Assert.Same(parameter, Assert.Single(adapter.GetFillParameters()));

            adapter.SelectCommand = null;
            Assert.Empty(adapter.GetFillParameters());
        }

        [Fact]
        public void FillThrowsOriginalExceptionWhenCommandExceptionHandlerThrows()
        {
            int exceptionCount = 0;
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = _ => { },
                CommandException = _ =>
                {
                    exceptionCount++;
                    throw new InvalidOperationException("handler failure");
                },
            };
            var error = new NotSupportedException("execution failure");
            using var connection = new TestConnection(true);
            using var command = new TestCommand { Connection = connection, ThrowException = error };
            using var tracingCommand = new TracingCommand(command, handler);
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { SelectCommand = tracingCommand };
            using var dataSet = new DataSet();

            // ハンドラーの例外は無視され、元の例外が throw される。
            Assert.Same(error, Assert.Throws<NotSupportedException>(() => adapter.Fill(dataSet)));
            Assert.Equal(1, exceptionCount);
        }

        [Fact]
        public void FillNotifiesHandlerOfSelectCommand()
        {
            // アダプターとコマンドのハンドラーが異なる場合も、 1 回の実行の通知はコマンドのハンドラーにそろって届く。
            var commandEvents = new List<string>();
            var adapterEvents = new List<string>();
            using var connection = new TestConnection(true);
            using var command = new TestCommand { Connection = connection };
            using var tracingCommand = new TracingCommand(command, CreateRecordingHandler(commandEvents));
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(CreateRecordingHandler(adapterEvents))) { SelectCommand = tracingCommand };
            using DataTable source = CreateFillSource();
            command.ExecuteReaderDataTable = source;
            using var dataSet = new DataSet();

            adapter.Fill(dataSet);
            command.ThrowException = new InvalidOperationException("fill failed");
            Assert.Throws<InvalidOperationException>(() => adapter.Fill(dataSet));

            Assert.Equal(new[] { "Executing", "Executed", "Executing", "Exception" }, commandEvents);
            Assert.Empty(adapterEvents);
        }
    }
}
