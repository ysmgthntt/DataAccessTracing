using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class TracingDataAdapterTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
    {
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

                    var dtTest = new DataTable();
                    {
                        dtTest.Columns.Add("colTest");
                        var newrow = dtTest.NewRow();
                        newrow["colTest"] = "TestValue";
                        dtTest.Rows.Add(newrow);
                    }
                    cmd.ExecuteAction = () => stopwatch.Advance(duration);
                    cmd.ExecuteReaderDataTable = dtTest;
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

#pragma warning disable xUnit2033 // Use the assertion return value instead of re-deriving it
                    Assert.Single(ds.Tables);
                    var dt = ds.Tables[0];
                    if (i == 0)
                    {
                        // Fill
                        Assert.Single(dt.Rows);
                        Assert.Equal("TestValue", dt.Rows[0]["colTest"]);
                    }
                    else
                    {
                        // FillSchema
                        Assert.Empty(dt.Rows);
                        Assert.Single(dt.Columns);
                        Assert.Equal("colTest", dt.Columns[0].ColumnName);
                    }
#pragma warning restore xUnit2033 // Use the assertion return value instead of re-deriving it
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

                    var dtTest = new DataTable();
                    {
                        dtTest.Columns.Add("colTest");
                        var newrow = dtTest.NewRow();
                        newrow["colTest"] = "TestValue";
                        dtTest.Rows.Add(newrow);
                    }
                    cmd.ExecuteReaderDataTable = dtTest;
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

#pragma warning disable xUnit2033 // Use the assertion return value instead of re-deriving it
                    Assert.Single(ds.Tables);
                    var dt = ds.Tables[0];
                    if (i == 0)
                    {
                        // Fill
                        Assert.Single(dt.Rows);
                        Assert.Equal("TestValue", dt.Rows[0]["colTest"]);
                    }
                    else
                    {
                        // FillSchema
                        Assert.Empty(dt.Rows);
                        Assert.Single(dt.Columns);
                        Assert.Equal("colTest", dt.Columns[0].ColumnName);
                    }
#pragma warning restore xUnit2033 // Use the assertion return value instead of re-deriving it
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
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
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
                using (var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection))
                using (var da = new TestDataAdapter())
                using (var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler)))
                {
                    tracingConnection.ConnectionString = "test";
                    tracingConnection.Open();
                    using var trans = tracingConnection.BeginTransaction();
                    tracingCommand.Connection = tracingConnection;
                    tracingCommand.Transaction = trans;

                    var dtTest = new DataTable();
                    {
                        dtTest.Columns.Add("colTest");
                        var newrow = dtTest.NewRow();
                        newrow["colTest"] = "TestValue";
                        dtTest.Rows.Add(newrow);
                    }
                    cmd.ExecuteReaderDataTable = dtTest;
                    tracingDataAdapter.SelectCommand = tracingCommand;
                    tracingDataAdapter.TableMappings.Add("Table", "ResultTable");

                    using var ds = new DataSet();
                    Assert.Empty(da.TableMappings);
                    if (i == 0)
                        tracingDataAdapter.Fill(ds);
                    else
                        tracingDataAdapter.FillSchema(ds, SchemaType.Mapped);
                    Assert.Single(da.TableMappings);

#pragma warning disable xUnit2033 // Use the assertion return value instead of re-deriving it
                    Assert.Single(ds.Tables);
                    var dt = ds.Tables[0];
                    if (i == 0)
                    {
                        // Fill
                        Assert.Single(dt.Rows);
                        Assert.Equal("TestValue", dt.Rows[0]["colTest"]);
                    }
                    else
                    {
                        // FillSchema
                        Assert.Empty(dt.Rows);
                        Assert.Single(dt.Columns);
                        Assert.Equal("colTest", dt.Columns[0].ColumnName);
                    }
#pragma warning restore xUnit2033 // Use the assertion return value instead of re-deriving it
                    Assert.Equal("ResultTable", dt.TableName);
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
        public void FillErrorForBaseOverloadIsRaisedOnce()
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
        public void UpdateDataSetSynchronizesSelectCommand()
        {
            using var connection = new TestConnection(true);
            using var first = new TestCommand { Connection = connection };
            using var second = new TestCommand { Connection = connection };
            using var wrapped = new TracingCommand(second, new TestTraceHandler());
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler()));
            using var dataSet = new DataSet();
            dataSet.Tables.Add("Table");

            adapter.SelectCommand = first;
            Assert.Equal(0, adapter.Update(dataSet));
            Assert.Same(first, inner.SelectCommand);

            adapter.SelectCommand = wrapped;
            Assert.Equal(0, adapter.Update(dataSet));
            Assert.Same(second, inner.SelectCommand);

            adapter.SelectCommand = null;
            Assert.Equal(0, adapter.Update(dataSet));
            Assert.Null(inner.SelectCommand);
        }

        [Fact]
        public void UpdateCopiesSettingsAndContinuesOnError()
        {
            using var connection = new TestConnection(true);
            using var command = new TestCommand { Connection = connection, ExecuteNonQueryResult = 1 };
            using var inner = new TestDataAdapter();
            var handler = new TestTraceHandler { CommandExecuting = _ => { }, CommandExecuted = _ => { } };
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler))
            {
                InsertCommand = command,
                AcceptChangesDuringUpdate = false,
                ContinueUpdateOnError = true,
                MissingMappingAction = MissingMappingAction.Error,
                MissingSchemaAction = MissingSchemaAction.Error,
            };
            adapter.TableMappings.Add("Table", "Table");
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));
            var row = table.Rows.Add("first");

            Assert.Equal(1, adapter.Update(dataSet));
            Assert.Equal(DataRowState.Added, row.RowState);
            Assert.False(inner.AcceptChangesDuringUpdate);
            Assert.True(inner.ContinueUpdateOnError);
            Assert.Equal(MissingMappingAction.Error, inner.MissingMappingAction);
            Assert.Equal(MissingSchemaAction.Error, inner.MissingSchemaAction);

            command.ThrowException = new InvalidOperationException("update failed");
            Assert.Equal(0, adapter.Update(dataSet));
            Assert.True(row.HasErrors);
            Assert.Equal(DataRowState.Added, row.RowState);

            row.ClearErrors();
            adapter.ContinueUpdateOnError = false;
            Assert.Throws<InvalidOperationException>(() => adapter.Update(dataSet));
            Assert.False(inner.ContinueUpdateOnError);
        }

        [Fact]
        public void FillSchemaByBase()
        {
            int unusedCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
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
                using (var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection))
                using (var da = new TestDataAdapter())
                using (var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler)))
                {
                    tracingConnection.ConnectionString = "test";
                    tracingConnection.Open();
                    using var trans = tracingConnection.BeginTransaction();
                    tracingCommand.Connection = tracingConnection;
                    tracingCommand.Transaction = trans;

                    var dtTest = new DataTable();
                    {
                        dtTest.Columns.Add("colTest");
                        var newrow = dtTest.NewRow();
                        newrow["colTest"] = "TestValue";
                        dtTest.Rows.Add(newrow);
                    }
                    cmd.ExecuteReaderDataTable = dtTest;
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

#pragma warning disable xUnit2033 // Use the assertion return value instead of re-deriving it
                    Assert.Single(ds.Tables);
                    var dt = ds.Tables[0];
                    Assert.Empty(dt.Rows);
                    Assert.Single(dt.Columns);
                    Assert.Equal("colTest", dt.Columns[0].ColumnName);
#pragma warning restore xUnit2033 // Use the assertion return value instead of re-deriving it
                }
            }
            Assert.Equal(0, unusedCount);
        }

        [Fact]
        public void UpdateDataSetTracesEachCommandInOrder()
        {
            var events = new List<string>();
            Guid executionId = default;
            var handler = new TestTraceHandler
            {
                CommandExecuting = info =>
                {
                    Assert.Equal("INSERT test", info.CommandText);
                    Assert.Equal("Update", info.ExecutionMethodName);
                    executionId = info.ExecutionId;
                    events.Add("before");
                },
                CommandExecuted = info =>
                {
                    Assert.Equal(executionId, info.ExecutionId);
                    Assert.Equal(1, info.RecordsAffected);
                    events.Add("after");
                },
            };
            using var connection = new TestConnection(true);
            using var command = new TestCommand { Connection = connection, CommandText = "INSERT test", ExecuteNonQueryResult = 1 };
            command.ExecuteAction = () => events.Add("execute");
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { InsertCommand = command };
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));
            table.Rows.Add("first");
            table.Rows.Add("second");

            Assert.Equal(2, adapter.Update(dataSet));
            Assert.Equal(new[] { "before", "execute", "after", "before", "execute", "after" }, events);

            var updatingProxy = adapter.GetPrivateFieldValue<object>("_updateRowUpdating");
            var updatedProxy = adapter.GetPrivateFieldValue<object>("_updateRowUpdated");
            Assert.NotNull(updatingProxy);
            Assert.NotNull(updatedProxy);
            events.Clear();
            table.Rows.Add("third");
            Assert.Equal(1, adapter.Update(dataSet));
            Assert.Equal(new[] { "before", "execute", "after" }, events);
            Assert.Same(updatingProxy, adapter.GetPrivateFieldValue<object>("_updateRowUpdating"));
            Assert.Same(updatedProxy, adapter.GetPrivateFieldValue<object>("_updateRowUpdated"));
        }

        [Fact]
        public void BatchUpdateIsNotTraced()
        {
            // バッチ更新では行ごとの開始と終了を対応付けられないため、トレースの対象外とする。
            var handler = new TestTraceHandler
            {
                CommandExecuting = (_) => Assert.Fail(),
                CommandExecuted = (_) => Assert.Fail(),
            };
            using var connection = new TestConnection(true);
            using var command = new TestCommand { Connection = connection, CommandText = "INSERT test" };
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { InsertCommand = command, UpdateBatchSize = 2 };
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));
            table.Rows.Add("first");
            table.Rows.Add("second");

            Assert.Equal(2, adapter.Update(dataSet));
            Assert.Null(adapter.GetPrivateFieldValue<object>("_updateRowUpdating"));
        }

        [Fact]
        public void BatchUpdateRunsOnInnerAdapterWithOtherOverloads()
        {
            // Update(DataSet) 以外のオーバーロードも、バッチ更新は内部のアダプターで実行し、トレースの対象外とする。
            var handler = new TestTraceHandler
            {
                CommandExecuting = (_) => Assert.Fail(),
                CommandExecuted = (_) => Assert.Fail(),
            };
            using var connection = new TestConnection(true);
            using var command = new TestCommand { Connection = connection, CommandText = "INSERT test" };
            using var tracingCommand = new TracingCommand(command, handler);
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { InsertCommand = tracingCommand, UpdateBatchSize = 2 };
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));

            void AddRows()
            {
                table.Rows.Add("first");
                table.Rows.Add("second");
            }

            AddRows();
            Assert.Equal(2, adapter.Update(table));
            AddRows();
            Assert.Equal(2, adapter.Update(dataSet, "Table"));
            AddRows();
            Assert.Equal(2, adapter.Update(table.Select("", "", DataViewRowState.Added)));
        }

        [Fact]
        public void UpdateDataSetDoesNotUseCompletedTransactionOfSelectCommand()
        {
            var transactionInfos = new List<TransactionInfo?>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                BeginTransaction = _ => { },
                CommitTransaction = _ => { },
                CommandExecuting = info => transactionInfos.Add(info.TransactionInfo),
                CommandExecuted = _ => { },
            };
            using var connection = new TestConnection(true);
            using var tracingConnection = new TracingConnection(connection, handler);
            using var innerTransaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var transaction = new TracingTransaction(innerTransaction, new TracingContext(handler), null, tracingConnection);
            using var innerSelectCommand = new TestCommand();
            using var selectCommand = new TracingCommand(innerSelectCommand, handler, tracingConnection) { Connection = tracingConnection, Transaction = transaction };
            // ラッパーのないコマンド（内部の CommandBuilder が作ったものなど）は、 SelectCommand からトランザクションの情報を取得する。
            using var insertCommand = new TestCommand { Connection = connection, Transaction = innerTransaction, ExecuteNonQueryResult = 1 };
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { SelectCommand = selectCommand, InsertCommand = insertCommand };
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));

            table.Rows.Add("first");
            adapter.Update(dataSet);

            // Npgsql のように、完了したトランザクションが SelectCommand に残る場合も、実行には使われない。
            transaction.Commit();
            table.Rows.Add("second");
            adapter.Update(dataSet);

            Assert.Equal(new TransactionInfo?[] { transaction.Info, null }, transactionInfos);
        }

        [Fact]
        public void PropertiesAndOperationsAreForwarded()
        {
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler()));

            adapter.ReturnProviderSpecificTypes = true;
            Assert.True(inner.ReturnProviderSpecificTypes);
            inner.ReturnProviderSpecificTypes = false;
            Assert.False(adapter.ReturnProviderSpecificTypes);
            adapter.UpdateBatchSize = 2;
            Assert.Equal(2, inner.UpdateBatchSize);
            inner.UpdateBatchSize = 3;
            Assert.Equal(3, adapter.UpdateBatchSize);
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
        public void UpdateDataSetMeasuresDurationOfEachCommand()
        {
            var stopwatches = new List<TestStopwatch>();
            var durations = new List<TimeSpan>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => Assert.Equal(TimeSpan.Zero, info.Duration),
                CommandExecuted = info => durations.Add(info.Duration),
            };
            var context = new TracingContext(handler, stopwatchFactory: () =>
            {
                var stopwatch = new TestStopwatch();
                stopwatches.Add(stopwatch);
                return stopwatch;
            });
            using var connection = new TestConnection(true);
            using var command = new TestCommand { Connection = connection, CommandText = "INSERT test", ExecuteNonQueryResult = 1 };
            // 行ごとに異なる時間を進め、各行の通知がそれぞれの実行時間になることを確認する。
            // Advance は計測中のストップウォッチにだけ加算されるため、実行中の行のストップウォッチだけが進む。
            command.ExecuteAction = () =>
            {
                foreach (var stopwatch in stopwatches)
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100 * stopwatches.Count));
            };
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, context) { InsertCommand = command };
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));
            table.Rows.Add("first");
            table.Rows.Add("second");

            Assert.Equal(2, adapter.Update(dataSet));
            Assert.Equal(2, stopwatches.Count);
            Assert.Equal(new[] { TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200) }, durations);
        }

        [Fact]
        public void UpdateDataSetUsesCallerFromEachUpdate()
        {
            var callers = new List<string?>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => callers.Add(info.CallerMethod?.Name),
                CommandExecuted = _ => { },
            };
            var context = new TracingContext(handler);
            using var connection = new TestConnection(true);
            using var command = new TestCommand { Connection = connection, ExecuteNonQueryResult = 1 };
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, context) { InsertCommand = command };
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));
            table.Rows.Add("first");

            Assert.Equal(1, UpdateFromFirstCaller(adapter, dataSet));
            table.Rows.Add("second");
            Assert.Equal(1, UpdateFromSecondCaller(adapter, dataSet));

            Assert.Equal(new[] { nameof(UpdateFromFirstCaller), nameof(UpdateFromSecondCaller) }, callers);
        }

        // Release ビルドでインライン化や末尾呼び出しの最適化によりフレームが消えないようにする。
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
        private static int UpdateFromFirstCaller(TracingDataAdapter adapter, DataSet dataSet) => adapter.Update(dataSet);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
        private static int UpdateFromSecondCaller(TracingDataAdapter adapter, DataSet dataSet) => adapter.Update(dataSet);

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
        public void UpdateContinuesWhenCommandExceptionHandlerThrows()
        {
            int exceptionCount = 0;
            var handler = new TestTraceHandler
            {
                CommandExecuting = _ => { },
                CommandException = _ =>
                {
                    exceptionCount++;
                    throw new InvalidOperationException("handler failure");
                },
            };
            using var connection = new TestConnection(true);
            using var command = new TestCommand { Connection = connection, ThrowException = new NotSupportedException("update failed") };
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { InsertCommand = command, ContinueUpdateOnError = true };
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));
            table.Rows.Add("first");

            // ハンドラーの例外は無視され、ContinueUpdateOnError により行のエラーとして扱われる。
            Assert.Equal(0, adapter.Update(dataSet));
            Assert.Equal(1, exceptionCount);
            Assert.True(table.Rows[0].HasErrors);
        }

        [Fact]
        public void UpdateDataSetTracesCommandFailure()
        {
            int started = 0, succeeded = 0, failed = 0;
            Guid executionId = default;
            var error = new InvalidOperationException("update failed");
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => { started++; executionId = info.ExecutionId; },
                CommandExecuted = _ => succeeded++,
                CommandException = info =>
                {
                    Assert.Equal(executionId, info.ExecutionId);
                    Assert.Same(error, info.Exception);
                    failed++;
                },
            };
            using var connection = new TestConnection(true);
            using var command = new TestCommand { Connection = connection, ThrowException = error };
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { InsertCommand = command, ContinueUpdateOnError = true };
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));
            table.Rows.Add("first");

            Assert.Equal(0, adapter.Update(dataSet));
            Assert.Equal(1, started);
            Assert.Equal(0, succeeded);
            Assert.Equal(1, failed);
            Assert.True(table.Rows[0].HasErrors);
        }

        [Fact]
        public void UpdateDataSetDoesNotTraceSkippedRow()
        {
            int started = 0;
            var handler = new TestTraceHandler { CommandExecuting = _ => started++ };
            using var connection = new TestConnection(true);
            using var command = new TestCommand { Connection = connection, ExecuteNonQueryResult = 1 };
            using var inner = new TestDataAdapter();
            inner.RowUpdating += (sender, e) => e.Status = UpdateStatus.SkipCurrentRow;
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { InsertCommand = command };
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));
            table.Rows.Add("first");

            Assert.Equal(0, adapter.Update(dataSet));
            Assert.Equal(0, started);
            Assert.Equal(DataRowState.Added, table.Rows[0].RowState);
        }

        [Fact]
        public void UpdateDataSetTracesCommandAssignedByRowUpdating()
        {
            string? observed = null;
            int completed = 0;
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => observed = info.GetParameterExpandedCommandText(),
                CommandExecuted = _ => completed++,
            };
            using var connection = new TestConnection(true);
            using var command = new TestCommand { Connection = connection, CommandText = "INSERT @value", ExecuteNonQueryResult = 1 };
            command.Parameters.Add(new TestParameter { ParameterName = "@value", DbType = DbType.String, Value = "generated" });
            using var inner = new TestDataAdapter();
            inner.RowUpdating += (sender, e) => e.Command = command;
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler));
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));
            table.Rows.Add("first");

            Assert.Equal(1, adapter.Update(dataSet));
            Assert.Equal("INSERT 'generated'", observed);
            Assert.Equal(1, completed);
        }

        [Fact]
        public void UpdateDataSetUsesInfoOfAssignedTracingCommand()
        {
            var executions = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                BeginTransaction = _ => { },
                RollbackTransaction = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = executions.Add,
            };
            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, handler) { ConnectionString = "test" };
            connection.Open();
            using var transaction = (TracingTransaction)connection.BeginTransaction();
            using var innerCommand = new TestCommand { CommandText = "INSERT test", ExecuteNonQueryResult = 1 };
            using var command = new TracingCommand(innerCommand, handler)
            {
                Connection = connection,
                Transaction = transaction,
            };
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { InsertCommand = command };
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));
            table.Rows.Add("first");

            Assert.Equal(1, adapter.Update(dataSet));
            var info = Assert.Single(executions);
            Assert.Same(command.GetPrivateFieldValue<CommandInfo>("_info"), info.CommandInfo);
            Assert.Same(connection.Info, info.ConnectionInfo);
            Assert.Same(transaction.Info, info.TransactionInfo);
        }

        [Fact]
        public void UpdateDataSetUsesSelectConnectionForGeneratedCommand()
        {
            var executions = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                BeginTransaction = _ => { },
                RollbackTransaction = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = executions.Add,
            };
            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, handler) { ConnectionString = "test" };
            connection.Open();
            using var transaction = (TracingTransaction)connection.BeginTransaction();
            using var innerSelect = new TestCommand { CommandText = "SELECT test" };
            using var select = new TracingCommand(innerSelect, handler)
            {
                Connection = connection,
                Transaction = transaction,
            };
            // コマンドビルダーと同じく、 SelectCommand の内部の接続とトランザクションを使うコマンドを設定する。
            using var generated = new TestCommand
            {
                Connection = innerConnection,
                Transaction = transaction.InnerTransaction,
                CommandText = "INSERT generated",
                ExecuteNonQueryResult = 1,
            };
            using var inner = new TestDataAdapter();
            inner.RowUpdating += (sender, e) => e.Command = generated;
            using var adapter = new TracingDataAdapter(inner, new TracingContext(handler)) { SelectCommand = select };
            using var dataSet = new DataSet();
            var table = dataSet.Tables.Add("Table");
            table.Columns.Add("Value", typeof(string));
            table.Rows.Add("first");

            Assert.Equal(1, adapter.Update(dataSet));
            var info = Assert.Single(executions);
            Assert.Equal("INSERT generated", info.CommandText);
            Assert.NotSame(select.GetPrivateFieldValue<CommandInfo>("_info"), info.CommandInfo);
            Assert.Same(connection.Info, info.ConnectionInfo);
            Assert.Same(transaction.Info, info.TransactionInfo);
        }

        [Fact]
        public void Update()
        {
            int unusedCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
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
                using (var insertCmd = new TestCommand())
                using (var updateCmd = new TestCommand())
                using (var deleteCmd = new TestCommand())
                using (var insertCommand = new TracingCommand(insertCmd, traceHandler, tracingConnection))
                using (var updateCommand = new TracingCommand(updateCmd, traceHandler, tracingConnection))
                using (var deleteCommand = new TracingCommand(deleteCmd, traceHandler, tracingConnection))
                using (var da = new TestDataAdapter())
                using (var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler)))
                {
                    tracingConnection.ConnectionString = "test";
                    tracingConnection.Open();
                    using var trans = tracingConnection.BeginTransaction();
                    insertCommand.Connection = tracingConnection;
                    updateCommand.Connection = tracingConnection;
                    deleteCommand.Connection = tracingConnection;
                    insertCommand.Transaction = trans;
                    updateCommand.Transaction = trans;
                    deleteCommand.Transaction = trans;
                    tracingDataAdapter.InsertCommand = insertCommand;
                    tracingDataAdapter.UpdateCommand = updateCommand;
                    tracingDataAdapter.DeleteCommand = deleteCommand;
                    tracingDataAdapter.TableMappings.Add("Table", "TestTable");

                    insertCmd.ExecuteNonQueryResult = 123;
                    updateCmd.ExecuteNonQueryResult = 456;
                    deleteCmd.ExecuteNonQueryResult = 789;

                    var dtTest = new DataTable();
                    {
                        dtTest.TableName = "TestTable";
                        dtTest.Columns.Add("colTest");
                        for (int r = 0; r < 6; r++)
                        {
                            var newrow = dtTest.NewRow();
                            newrow["colTest"] = "TestValue";
                            dtTest.Rows.Add(newrow);
                            if (r >= 2)
                                newrow.AcceptChanges();
                        }
                        dtTest.Rows[2]["colTest"] = "modified1";
                        dtTest.Rows[3]["colTest"] = "modified2";
                        dtTest.Rows[4].Delete();
                        dtTest.Rows[5].Delete();
                    }

                    using var ds = new DataSet();
                    ds.Tables.Add(dtTest);

                    Assert.True(ds.HasChanges());
                    Assert.Empty(da.TableMappings);
                    int result;
                    if (i == 0)
                        // Update by InnerDataAdapter
                        result = tracingDataAdapter.Update(ds);
                    else
                        // Update by base
                        result = tracingDataAdapter.Update(dtTest);
                    Assert.Equal(6, result);
                    Assert.False(ds.HasChanges());
                    if (i == 0)
                        Assert.Single(da.TableMappings);
                    else
                        Assert.Empty(da.TableMappings);
                }
            }
            Assert.Equal(0, unusedCount);
        }

        [Fact]
        public void DisposeTest()
        {
            var traceHandler = new TestTraceHandler();
#pragma warning disable CA2000
            var da = new TestDataAdapter();
#pragma warning restore CA2000
            var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler));
            Assert.False(da.IsDisposed);
            tracingDataAdapter.Dispose();
            Assert.True(da.IsDisposed);
        }

        [Fact]
        public void DisposeLeak()
        {
            int leakCount = 0;
            void Test()
            {
                Guid id = default;
                var traceHandler = new TestTraceHandler
                {
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.DataAdapter, info.Kind);
                        Assert.Equal(id, info.Id);
                        Assert.Equal(nameof(TracingDataAdapterTest), info.CreationMethod?.DeclaringType?.Name);
                        Assert.Equal(nameof(DisposeLeak), info.CreationMethod?.Name);
                        leakCount++;
                    },
                };
#pragma warning disable CA2000
                var da = new TestDataAdapter();
                var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler));
#pragma warning restore CA2000
                var info = tracingDataAdapter.GetPrivateFieldValue<DataAdapterInfo>("_info");
                id = info?.Id ?? default;
                Assert.Equal(0, leakCount);
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);
        }

        [Fact]
        public void Unused()
        {
            int unusedCount = 0;
            Guid id = default;
            var traceHandler = new TestTraceHandler
            {
                UnusedObjectDetected = (info) =>
                {
                    Assert.Equal(DbObjectKind.DataAdapter, info.Kind);
                    Assert.Equal(id, info.Id);
                    Assert.Equal(nameof(TracingDataAdapterTest), info.CreationMethod?.DeclaringType?.Name);
                    Assert.Equal(nameof(Unused), info.CreationMethod?.Name);
                    unusedCount++;
                },
            };
#pragma warning disable CA2000
            TracingDataAdapter CreateTracingDataAdapter() => new(new TestDataAdapter(), new TracingContext(traceHandler));
#pragma warning restore CA2000
            using (var tracingDataAdapter = CreateTracingDataAdapter())
            {
                var info = tracingDataAdapter.GetPrivateFieldValue<DataAdapterInfo>("_info");
                id = info?.Id ?? default;
                Assert.Equal(0, unusedCount);
            }
            Assert.Equal(1, unusedCount);
        }

        [Fact]
        public void RowUpdating()
        {
            int rowUpdatingCount = 0;
            var traceHandler = new TestTraceHandler();
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, traceHandler);
            using var da = new TestDataAdapter();
            using var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler));
            using var dt = new DataTable();
            var row = dt.NewRow();
            var tm = new DataTableMapping();
            void TracingDataAdapter_RowUpdating(object? sender, RowUpdatingEventArgs e)
            {
                Assert.Equal(row, e.Row);
                Assert.Equal(cmd, e.Command);
                Assert.Equal(StatementType.Select, e.StatementType);
                Assert.Equal(tm, e.TableMapping);
                rowUpdatingCount++;
            }
            tracingDataAdapter.RowUpdating += TracingDataAdapter_RowUpdating;
            Assert.Equal(0, rowUpdatingCount);
            da.RaiseRowUpdatingEvent(row, cmd, StatementType.Select, tm);
            Assert.Equal(1, rowUpdatingCount);
            da.RaiseRowUpdatingEvent(row, cmd, StatementType.Select, tm);
            Assert.Equal(2, rowUpdatingCount);
            tracingDataAdapter.RowUpdating -= TracingDataAdapter_RowUpdating;
            da.RaiseRowUpdatingEvent(row, cmd, StatementType.Select, tm);
            Assert.Equal(2, rowUpdatingCount);
        }

        [Fact]
        public void RowUpdated()
        {
            int rowUpdatedCount = 0;
            var traceHandler = new TestTraceHandler();
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, traceHandler);
            using var da = new TestDataAdapter();
            using var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler));
            using var dt = new DataTable();
            var row = dt.NewRow();
            var tm = new DataTableMapping();
            void TracingDataAdapter_RowUpdated(object? sender, RowUpdatedEventArgs e)
            {
                Assert.Equal(row, e.Row);
                Assert.Equal(cmd, e.Command);
                Assert.Equal(StatementType.Update, e.StatementType);
                Assert.Equal(tm, e.TableMapping);
                rowUpdatedCount++;
            }
            tracingDataAdapter.RowUpdated += TracingDataAdapter_RowUpdated;
            Assert.Equal(0, rowUpdatedCount);
            da.RaiseRowUpdatedEvent(row, cmd, StatementType.Update, tm);
            Assert.Equal(1, rowUpdatedCount);
            da.RaiseRowUpdatedEvent(row, cmd, StatementType.Update, tm);
            Assert.Equal(2, rowUpdatedCount);
            tracingDataAdapter.RowUpdated -= TracingDataAdapter_RowUpdated;
            da.RaiseRowUpdatedEvent(row, cmd, StatementType.Update, tm);
            Assert.Equal(2, rowUpdatedCount);
        }
    }
}
