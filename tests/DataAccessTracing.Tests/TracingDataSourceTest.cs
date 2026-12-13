#if LIBRARY_NET
using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class TracingDataSourceTest
    {
        private sealed class DataSourceProviderFactory : DbProviderFactory
        {
            public TestDataSource? LastDataSource { get; private set; }
            public string? ConnectionString { get; private set; }

            public override DbDataSource CreateDataSource(string connectionString)
            {
                ConnectionString = connectionString;
                return LastDataSource = new TestDataSource();
            }
        }

        [Fact]
        public async Task ContextIsReusedAcrossDataSourceCreationPaths()
        {
            var handler = new TestTraceHandler { ConnectionOpened = _ => { }, ConnectionClosed = _ => { } };
            var factory = new TracingProviderFactory(new DataSourceProviderFactory(), handler);
            using var factorySource = Assert.IsType<TracingDataSource>(factory.CreateDataSource("test"));
            using var inner = new TestDataSource();
            using var direct = new TracingDataSource(inner, handler);

            foreach (var source in new[] { direct, factorySource })
            {
                using var connection = source.CreateConnection();
                using var opened = source.OpenConnection();
                using var asyncOpened = await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
                using var command = source.CreateCommand("SELECT 1");
                using var batch = source.CreateBatch();
                var original = connection.GetPrivateFieldValue<TracingContext>("_context")!;
                Assert.Same(handler, original.TraceHandler);
                Assert.Same(original, opened.GetPrivateFieldValue<TracingContext>("_context"));
                Assert.Same(original, asyncOpened.GetPrivateFieldValue<TracingContext>("_context"));
                Assert.Same(original, command.GetPrivateFieldValue<TracingContext>("_context"));
                Assert.Same(original, batch.GetPrivateFieldValue<TracingContext>("_context"));
                using var child = connection.CreateCommand();
                Assert.Same(original, child.GetPrivateFieldValue<TracingContext>("_context"));

                if (ReferenceEquals(source, factorySource))
                {
                    Assert.Same(original, factory.ContextStore.Current);
                    factory.IsParameterValidationEnabled = !original.IsParameterValidationEnabled;
                }
                else
                {
                    source.IsParameterValidationEnabled = original.IsParameterValidationEnabled;
                    using var unchanged = source.CreateCommand("SELECT 2");
                    Assert.Same(original, unchanged.GetPrivateFieldValue<TracingContext>("_context"));
                    source.IsParameterValidationEnabled = !original.IsParameterValidationEnabled;
                }

                using var updatedCommand = source.CreateCommand("SELECT 3");
                using var updatedBatch = source.CreateBatch();
                using var updatedConnection = source.CreateConnection();
                var updated = updatedCommand.GetPrivateFieldValue<TracingContext>("_context")!;
                Assert.NotSame(original, updated);
                Assert.Equal(!original.IsParameterValidationEnabled, updated.IsParameterValidationEnabled);
                Assert.Equal(original.ParameterBindingMode, updated.ParameterBindingMode);
                Assert.Same(handler, updated.TraceHandler);
                Assert.Same(updated, updatedBatch.GetPrivateFieldValue<TracingContext>("_context"));
                Assert.Same(updated, updatedConnection.GetPrivateFieldValue<TracingContext>("_context"));
                using var laterChild = connection.CreateCommand();
                Assert.Same(original, laterChild.GetPrivateFieldValue<TracingContext>("_context"));
                Assert.Equal(ParameterBindingMode.Named, original.ParameterBindingMode);
            }
        }

        [Fact]
        public async Task BindingModeFlowsThroughDataSourceAndBatch()
        {
            var texts = new List<string>();
            var invalid = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info => texts.Add(info.GetParameterExpandedCommandText()),
                CommandExecuted = _ => { },
                InvalidParameterDetected = details => invalid.Add(details),
            };
            var options = new DataAccessTracingOptions { TraceHandler = handler, ParameterBindingMode = ParameterBindingMode.Positional };
            var factory = new TracingProviderFactory(new DataSourceProviderFactory(), options);
            using var fromFactory = Assert.IsType<TracingDataSource>(factory.CreateDataSource("test"));
            using var inner = new TestDataSource();
            using var direct = new TracingDataSource(inner, options);
            direct.IsParameterValidationEnabled = true;
            factory.IsParameterValidationEnabled = true;

            foreach (var source in new[] { direct, fromFactory })
            {
                using var created = source.CreateConnection();
                created.ConnectionString = "test";
                created.Open();
                using var opened = source.OpenConnection();
                using var asyncOpened = await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
                foreach (var connection in new[] { created, opened, asyncOpened })
                {
                    var connectionFactory = Assert.IsType<TracingProviderFactory>(DbProviderFactories.GetFactory(connection));
                    Assert.Equal(ParameterBindingMode.Positional, connectionFactory.ContextStore.Current.ParameterBindingMode);
                    using var command = connection.CreateCommand();
                    command.CommandType = CommandType.Text;
                    command.CommandText = "SELECT ?";
                    command.Parameters.Add(new TestParameter { ParameterName = "", Value = 42, DbType = DbType.Int32 });
                    command.ExecuteNonQuery();
                    using var connectionBatch = connection.CreateBatch();
                    var connectionBatchCommand = connectionBatch.CreateBatchCommand();
                    connectionBatchCommand.CommandText = "SELECT ?";
                    connectionBatchCommand.Parameters.Add(new TestParameter { ParameterName = "", Value = 42, DbType = DbType.Int32 });
                    connectionBatch.BatchCommands.Add(connectionBatchCommand);
                    connectionBatch.ExecuteNonQuery();
                }
                using var batch = source.CreateBatch();
                var batchCommand = batch.CreateBatchCommand();
                batchCommand.CommandText = "SELECT ?";
                batchCommand.Parameters.Add(new TestParameter { ParameterName = "", Value = 42, DbType = DbType.Int32 });
                batch.BatchCommands.Add(batchCommand);
                batch.ExecuteNonQuery();
                using var sourceCommand = source.CreateCommand("SELECT ?");
                sourceCommand.Parameters.Add(new TestParameter { ParameterName = "", Value = 42, DbType = DbType.Int32 });
                Assert.Throws<InvalidOperationException>(() => sourceCommand.ExecuteNonQuery());
            }
            Assert.Equal(16, texts.Count);
            Assert.All(texts, text => Assert.Equal("SELECT 42", text));
            Assert.Empty(invalid);
        }

        [Fact]
        public void PublicConstructorValidatesArguments()
        {
            Assert.True(typeof(TracingDataSource).IsPublic);
            using var inner = new TestDataSource();
            var handler = new TestTraceHandler();
            Assert.Throws<ArgumentNullException>("innerDataSource", () => new TracingDataSource(null!));
            Assert.Throws<ArgumentNullException>("innerDataSource", () => new TracingDataSource(null!, handler));
            Assert.Throws<ArgumentNullException>("traceHandler", () => new TracingDataSource(inner, (DataAccessTraceHandler)null!));
            using var source = new TracingDataSource(inner, handler);
            Assert.Equal(DataAccessTrace.IsParameterValidationEnabledDefault, source.IsParameterValidationEnabled);
        }

        [Fact]
        public void PublicConstructorRejectsTracingDataSource()
        {
            int leakCount = 0;
            var handler = new TestTraceHandler { DisposeLeakDetected = _ => leakCount++ };
            using var inner = new TestDataSource();
            using var tracing = new TracingDataSource(inner, handler);
            void Test()
            {
                Assert.Throws<ArgumentException>("innerDataSource", () => new TracingDataSource(tracing));
                Assert.Throws<ArgumentException>("innerDataSource", () => new TracingDataSource(tracing, handler));
                Assert.Throws<ArgumentException>("innerDataSource", () => new TracingDataSource(tracing, new DataAccessTracingOptions { TraceHandler = handler }));
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);
        }

        [Fact]
        public void DisposeLeakIsNotDetectedWhenConstructorFails()
        {
            int leakCount = 0;
            var handler = new TestTraceHandler { DisposeLeakDetected = _ => leakCount++ };
            using var inner = new TestDataSource();
            void Test()
            {
                var options = new DataAccessTracingOptions { TraceHandler = handler, StackTraceExcludedNamespacePrefixes = [null!] };
                Assert.Throws<ArgumentException>(() => new TracingDataSource(inner, options));
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DirectCreationPropagatesValidationAndHandler(bool validationEnabled)
        {
            var invalid = new List<InvalidParameterDetails>();
            var executing = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info => executing.Add(info),
                CommandExecuted = _ => { },
                CommandException = _ => { },
                InvalidParameterDetected = details => invalid.Add(details),
            };
            using var inner = new TestDataSource();
            using var source = new TracingDataSource(inner, handler) { IsParameterValidationEnabled = validationEnabled };
            using var connection = source.OpenConnection();
            var connectionFactory = Assert.IsType<TracingProviderFactory>(DbProviderFactories.GetFactory(connection));
            Assert.Equal(validationEnabled, connectionFactory.IsParameterValidationEnabled);
            using var connectionCommand = connection.CreateCommand();
            connectionCommand.CommandText = "SELECT 1";
            connectionCommand.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 1 });
            connectionCommand.ExecuteNonQuery();
            using var command = source.CreateCommand("SELECT 2");
            command.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 2 });
            Assert.Throws<InvalidOperationException>(() => command.ExecuteNonQuery());
            using var batch = source.CreateBatch();
            var batchCommand = batch.CreateBatchCommand();
            batchCommand.CommandText = "SELECT 3";
            batchCommand.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 3 });
            batch.BatchCommands.Add(batchCommand);
            batch.ExecuteNonQuery();

            Assert.Equal(new[] { "SELECT 1", "SELECT 2", "SELECT 3" }, executing.Select(info => info.CommandText));
            Assert.Equal(validationEnabled ? 3 : 0, invalid.Count);
            if (validationEnabled)
                Assert.Equal(executing, invalid.Select(details => details.ExecutionInfo));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task FactoryDataSourceUsesCurrentFactoryValidationSetting(bool initialValue)
        {
            var invalid = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                CommandException = _ => { },
                InvalidParameterDetected = details => invalid.Add(details),
            };
            var factory = new TracingProviderFactory(new DataSourceProviderFactory(), handler)
            {
                IsParameterValidationEnabled = initialValue,
            };
            using var source = Assert.IsType<TracingDataSource>(factory.CreateDataSource("input"));
            Assert.Equal(initialValue, source.IsParameterValidationEnabled);
            Assert.Throws<InvalidOperationException>(() => source.IsParameterValidationEnabled = initialValue);
            Assert.Throws<InvalidOperationException>(() => source.IsParameterValidationEnabled = !initialValue);
            Assert.Equal(initialValue, factory.IsParameterValidationEnabled);
            Assert.Equal(initialValue, source.IsParameterValidationEnabled);

            foreach (var enabled in new[] { initialValue, !initialValue, initialValue })
            {
                factory.IsParameterValidationEnabled = enabled;
                Assert.Equal(enabled, source.IsParameterValidationEnabled);
                invalid.Clear();

                using var command = source.CreateCommand("SELECT 1");
                command.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 1 });
                Assert.Throws<InvalidOperationException>(() => command.ExecuteNonQuery());

                using var batch = source.CreateBatch();
                var batchCommand = batch.CreateBatchCommand();
                batchCommand.CommandText = "SELECT 2";
                batchCommand.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 2 });
                batch.BatchCommands.Add(batchCommand);
                batch.ExecuteNonQuery();

                using var createdConnection = source.CreateConnection();
                createdConnection.ConnectionString = "test";
                createdConnection.Open();
                using var openedConnection = source.OpenConnection();
                using var asyncConnection = await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
                foreach (var connection in new[] { createdConnection, openedConnection, asyncConnection })
                {
                    Assert.Same(factory, DbProviderFactories.GetFactory(connection));
                    using var connectionCommand = connection.CreateCommand();
                    connectionCommand.CommandText = "SELECT 3";
                    connectionCommand.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 3 });
                    connectionCommand.ExecuteNonQuery();
                }

                Assert.Equal(enabled ? 5 : 0, invalid.Count);
                if (enabled)
                    Assert.Equal(new[] { "SELECT 1", "SELECT 2", "SELECT 3", "SELECT 3", "SELECT 3" }, invalid.Select(details => details.ExecutionInfo.CommandText));
            }
        }

        [Fact]
        public void DirectDataSourceValidationCanBeChanged()
        {
            using var inner = new TestDataSource();
            using var source = new TracingDataSource(inner, new TestTraceHandler());
            source.IsParameterValidationEnabled = true;
            Assert.True(source.IsParameterValidationEnabled);
            source.IsParameterValidationEnabled = false;
            Assert.False(source.IsParameterValidationEnabled);
        }

        [Fact]
        public async Task FactoryWrapsDataSourceAndCallsProviderOverrides()
        {
            var innerFactory = new DataSourceProviderFactory();
            var opened = new List<ConnectionInfo>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = info => opened.Add(info),
                ConnectionClosed = _ => { },
            };
            var factory = new TracingProviderFactory(innerFactory, handler);
            using var source = Assert.IsType<TracingDataSource>(factory.CreateDataSource("input"));
            var inner = Assert.IsType<TestDataSource>(innerFactory.LastDataSource);
            Assert.Equal("input", innerFactory.ConnectionString);
            Assert.Equal(inner.ConnectionString, source.ConnectionString);

            using var closed = Assert.IsType<TracingConnection>(source.CreateConnection());
            Assert.Equal(ConnectionState.Closed, closed.State);
            Assert.IsType<TestConnection>(closed.InnerConnection);
            Assert.Same(factory, DbProviderFactories.GetFactory(closed));
            using var openedConnection = Assert.IsType<TracingConnection>(source.OpenConnection());
            using var asyncConnection = Assert.IsType<TracingConnection>(await source.OpenConnectionAsync(TestContext.Current.CancellationToken));
            Assert.Equal(ConnectionState.Open, openedConnection.State);
            Assert.Equal(ConnectionState.Open, asyncConnection.State);
            Assert.Equal(2, opened.Count);
            Assert.Same(openedConnection.Info, opened[0]);
            Assert.Same(asyncConnection.Info, opened[1]);
            Assert.Equal(1, inner.CreateConnectionCount);
            Assert.Equal(1, inner.OpenConnectionCount);
            Assert.Equal(1, inner.OpenConnectionAsyncCount);
            Assert.Equal(TestContext.Current.CancellationToken, inner.CancellationToken);
        }

        [Fact]
        public void FactoryWrapsCustomDataSourceOnEveryCall()
        {
            var innerFactory = new DataSourceProviderFactory();
            var factory = new TracingProviderFactory(innerFactory, new TestTraceHandler());
            using var first = Assert.IsType<TracingDataSource>(factory.CreateDataSource("first"));
            var firstInner = innerFactory.LastDataSource;

            // 2 回目以降は初回の判定結果を使い、内部のデータソースを破棄せずにラップする。
            using var second = Assert.IsType<TracingDataSource>(factory.CreateDataSource("second"));
            var secondInner = Assert.IsType<TestDataSource>(innerFactory.LastDataSource);
            Assert.NotSame(firstInner, secondInner);
            Assert.Equal("second", innerFactory.ConnectionString);
            Assert.Equal(0, secondInner.DisposeCount);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CommandsAndBatchesUseHandlerAndValidationSetting(bool validationEnabled)
        {
            var executing = new List<CommandExecutionInfo>();
            var invalid = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => executing.Add(info),
                CommandExecuted = _ => { },
                CommandException = _ => { },
                InvalidParameterDetected = details => invalid.Add(details),
            };
            var innerFactory = new DataSourceProviderFactory();
            var factory = new TracingProviderFactory(innerFactory, handler) { IsParameterValidationEnabled = validationEnabled };
            using var source = factory.CreateDataSource("input");
            var inner = Assert.IsType<TestDataSource>(innerFactory.LastDataSource);
            using var command = Assert.IsType<TracingCommand>(source.CreateCommand("SELECT 1"));
            Assert.Equal("SELECT 1", inner.CommandText);
            Assert.Equal("SELECT 1", command.CommandText);
            command.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 1 });
            Assert.Throws<InvalidOperationException>(() => command.ExecuteNonQuery());

            using var batch = Assert.IsType<TracingBatch>(source.CreateBatch());
            var batchCommand = batch.CreateBatchCommand();
            batchCommand.CommandText = "SELECT 2";
            batchCommand.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 2 });
            batch.BatchCommands.Add(batchCommand);
            batch.ExecuteNonQuery();
            Assert.Equal(1, inner.CreateCommandCount);
            Assert.Equal(1, inner.CreateBatchCount);
            Assert.Equal(2, executing.Count);
            Assert.False(executing[0].IsInBatch);
            Assert.True(executing[1].IsInBatch);
            Assert.Equal(validationEnabled ? 2 : 0, invalid.Count);
            if (validationEnabled)
            {
                Assert.Same(executing[0], invalid[0].ExecutionInfo);
                Assert.Same(executing[1], invalid[1].ExecutionInfo);
            }
        }

        [Fact]
        public async Task InheritedOpenImplementationsAreDispatched()
        {
            var handler = new TestTraceHandler { ConnectionOpened = _ => { }, ConnectionClosed = _ => { } };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            using var inner = new DefaultTestDataSource();
            using var source = new TracingDataSource(inner, factory);
            using var connection = source.OpenConnection();
            using var asyncConnection = await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
            Assert.IsType<TracingConnection>(connection);
            Assert.IsType<TracingConnection>(asyncConnection);
            Assert.Equal(ConnectionState.Open, connection.State);
            Assert.Equal(ConnectionState.Open, asyncConnection.State);
        }

        [Fact]
        public void InheritedCommandImplementationExecutes()
        {
            var executing = new List<string>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => executing.Add(info.CommandText),
                CommandExecuted = _ => { },
            };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            using var inner = new DefaultTestDataSource();
            using var source = new TracingDataSource(inner, factory);
            using var command = source.CreateCommand("SELECT 1");
            Assert.Equal(0, command.ExecuteNonQuery());
            Assert.Equal("SELECT 1", Assert.Single(executing));
        }

        [Fact]
        public void NpgsqlDataSourceCreatesTracingObjects()
        {
            var factory = new TracingProviderFactory(Npgsql.NpgsqlFactory.Instance, new TestTraceHandler());
            using var source = factory.CreateDataSource("Host=localhost;Database=test");
            Assert.IsType<TracingDataSource>(source);
            using var connection = source.CreateConnection();
            using var command = source.CreateCommand("SELECT 1");
            using var batch = source.CreateBatch();
            Assert.IsType<TracingConnection>(connection);
            Assert.Equal("SELECT 1", Assert.IsType<TracingCommand>(command).CommandText);
            Assert.IsType<TracingBatch>(batch);
            Assert.IsType<Npgsql.NpgsqlBatchCommand>(batch.CreateBatchCommand());
        }

        [Fact]
        public async Task ProviderExceptionsAndCancellationPropagate()
        {
            var handler = new TestTraceHandler();
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            var error = new InvalidOperationException("source error");
            using var inner = new TestDataSource { Error = error };
            using var source = new TracingDataSource(inner, factory);
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => source.CreateConnection()));
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => source.OpenConnection()));
            Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(async () => await source.OpenConnectionAsync(TestContext.Current.CancellationToken)));
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => source.CreateCommand()));
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => source.CreateBatch()));
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await source.OpenConnectionAsync(cancellation.Token));
            Assert.Equal(cancellation.Token, inner.CancellationToken);
        }

        [Fact]
        public async Task InnerConnectionIsDisposedWhenWrappingFails()
        {
            var handler = new TestTraceHandler { ConnectionOpened = _ => throw new InvalidOperationException() };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            using var inner = new TestDataSource();
            using var source = new TracingDataSource(inner, factory);

            Assert.Throws<InvalidOperationException>(() => source.OpenConnection());
            Assert.True(inner.LastConnection!.IsDisposed);

            await Assert.ThrowsAsync<InvalidOperationException>(async () => await source.OpenConnectionAsync(TestContext.Current.CancellationToken));
            Assert.True(inner.LastConnection!.IsDisposed);
        }

        [Fact]
        public async Task HandlerExceptionIsKeptWhenInnerConnectionDisposeThrows()
        {
            var handlerError = new InvalidOperationException("handler failure");
            var handler = new TestTraceHandler { ConnectionOpened = _ => throw handlerError };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            using var inner = new TestDataSource { ConnectionDisposeException = new NotSupportedException("dispose failure") };
            using var source = new TracingDataSource(inner, factory);

            // 破棄時の例外は無視され、きっかけとなったハンドラーの例外が throw される。
            Assert.Same(handlerError, Assert.Throws<InvalidOperationException>(() => source.OpenConnection()));
            Assert.True(inner.LastConnection!.IsDisposed);

            Assert.Same(handlerError, await Assert.ThrowsAsync<InvalidOperationException>(async () => await source.OpenConnectionAsync(TestContext.Current.CancellationToken)));
            Assert.True(inner.LastConnection!.IsDisposed);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task DisposeForwardsWithoutReportingDataSourceUnused(bool asyncDispose, bool used)
        {
            var unused = new List<DbObjectInfo>();
            var handler = new TestTraceHandler { UnusedObjectDetected = info => unused.Add(info) };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            using var inner = new TestDataSource();
            var source = new TracingDataSource(inner, factory);
            if (used)
            {
                using var connection = source.CreateConnection();
            }
            if (asyncDispose)
                await source.DisposeAsync();
            else
                source.Dispose();
            Assert.Equal(asyncDispose ? 1 : 0, inner.DisposeAsyncCount);
            Assert.Equal(asyncDispose ? 0 : 1, inner.DisposeCount);
            Assert.DoesNotContain(unused, info => info.Kind == DbObjectKind.DataSource);
        }

        [Fact]
        public async Task DefaultDataSourceTest()
        {
            int openCount = 0, closeCount = 0, executingCount = 0, executedCount = 0, dataReaderClosedCount = 0;
            string? sql = null;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) =>
                {
                    openCount++;
                },
                ConnectionClosed = (_) =>
                {
                    closeCount++;
                },
                CommandExecuting = (info) =>
                {
                    Assert.Equal(sql, info.CommandText);
                    executingCount++;
                },
                CommandExecuted = (info) =>
                {
                    Assert.Equal(sql, info.CommandText);
                    executedCount++;
                },
                DataReaderClosed = (info) =>
                {
                    Assert.Equal(1, info.RowCount);
                    dataReaderClosedCount++;
                },
            };
            var testData = new DataTable();
            testData.Columns.Add("Id", typeof(int));
            testData.Columns.Add("Value", typeof(string));
            var row1 = testData.NewRow();
            row1["Id"] = 1;
            row1["Value"] = "Val1";
            testData.Rows.Add(row1);
            var factory = new TracingProviderFactory(new TestProviderFactory() { ExecuteReaderDataTable = testData }, traceHandler);
            using var dataSource = factory.CreateDataSource("ConnectionString");
            using (var connection = dataSource.CreateConnection())
            {
                Assert.Equal(0, openCount);
                connection.Open();
                Assert.Equal(1, openCount);
                Assert.Equal(0, closeCount);
            }
            Assert.Equal(1, closeCount);
            Assert.Equal(1, openCount);
            using (var connection = dataSource.OpenConnection())
            {
                Assert.Equal(2, openCount);
                Assert.Equal(1, closeCount);
            }
            Assert.Equal(2, closeCount);
            using (var command = dataSource.CreateCommand())
            {
                sql = "SELECT * FROM TestTable WHERE ID = 1";
                command.CommandText = sql;
                Assert.Equal(2, openCount);
                Assert.Equal(2, closeCount);
                Assert.Equal(0, executingCount);
                Assert.Equal(0, executedCount);
                command.ExecuteScalar();
                Assert.Equal(3, openCount);
                Assert.Equal(3, closeCount);
                Assert.Equal(1, executingCount);
                Assert.Equal(1, executedCount);
                command.ExecuteNonQuery();
                Assert.Equal(4, openCount);
                Assert.Equal(4, closeCount);
                Assert.Equal(2, executingCount);
                Assert.Equal(2, executedCount);
                using (var dr = command.ExecuteReader(CommandBehavior.CloseConnection))
                {
                    Assert.Equal(5, openCount);
                    Assert.Equal(4, closeCount);
                    Assert.Equal(3, executingCount);
                    Assert.Equal(3, executedCount);
                    Assert.Equal(0, dataReaderClosedCount);
                    if (dr.Read())
                    {
                        Assert.Equal(1, dr.GetInt32(dr.GetOrdinal("Id")));
                        Assert.Equal("Val1", dr.GetString(dr.GetOrdinal("Value")));
                    }
                }
                Assert.Equal(5, closeCount);
                Assert.Equal(1, dataReaderClosedCount);
            }
            using (var command = dataSource.CreateCommand())
            {
                sql = "SELECT * FROM TestTable WHERE ID = 2";
                command.CommandText = sql;
                Assert.Equal(5, openCount);
                Assert.Equal(5, closeCount);
                Assert.Equal(3, executingCount);
                Assert.Equal(3, executedCount);
                await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
                Assert.Equal(6, openCount);
                Assert.Equal(6, closeCount);
                Assert.Equal(4, executingCount);
                Assert.Equal(4, executedCount);
                await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
                Assert.Equal(7, openCount);
                Assert.Equal(7, closeCount);
                Assert.Equal(5, executingCount);
                Assert.Equal(5, executedCount);
                await using (var dr = await command.ExecuteReaderAsync(CommandBehavior.CloseConnection, TestContext.Current.CancellationToken))
                {
                    Assert.Equal(8, openCount);
                    Assert.Equal(7, closeCount);
                    Assert.Equal(6, executingCount);
                    Assert.Equal(6, executedCount);
                    Assert.Equal(1, dataReaderClosedCount);
                    if (await dr.ReadAsync(TestContext.Current.CancellationToken))
                    {
                        Assert.Equal(1, await dr.GetFieldValueAsync<int>(dr.GetOrdinal("Id"), TestContext.Current.CancellationToken));
                        Assert.Equal("Val1", await dr.GetFieldValueAsync<string>(dr.GetOrdinal("Value"), TestContext.Current.CancellationToken));
                    }
                }
                Assert.Equal(8, closeCount);
                Assert.Equal(2, dataReaderClosedCount);
            }
            Assert.Equal(8, openCount);
            Assert.Equal(8, closeCount);
            Assert.Equal(6, executingCount);
            Assert.Equal(6, executedCount);
            Assert.Equal(2, dataReaderClosedCount);
        }
    }
}
#endif
