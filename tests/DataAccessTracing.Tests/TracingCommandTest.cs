using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

#pragma warning disable IDE0017
#pragma warning disable IDE0039

namespace DataAccessTracing.Tests
{
    public class TracingCommandTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
    {
        [Fact]
        public void EmptyParameterNameDoesNotPreventExecutionWhenValidationIsDisabled()
        {
            string? expandedText = null;
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => expandedText = info.GetParameterExpandedCommandText(),
                CommandExecuted = _ => { },
            };
            using var connection = new TestConnection(true);
            using var inner = new TestCommand { Connection = connection, CommandText = "SELECT ?", CommandType = CommandType.Text, ExecuteNonQueryResult = 7 };
            inner.Parameters.Add(new TestParameter { ParameterName = "", Value = 42 });
            using var command = new TracingCommand(inner, handler);

            Assert.Equal(7, command.ExecuteNonQuery());
            Assert.Equal("SELECT ?", expandedText);
        }

        [Fact]
        public void BindingModeFlowsThroughRawConnectionAndTransaction()
        {
            foreach (bool throughTransaction in new[] { false, true })
            {
                var texts = new List<string>();
                var handler = new TestTraceHandler
                {
                    ConnectionOpened = _ => { },
                    ConnectionClosed = _ => { },
                    CommandExecuting = info => texts.Add(info.GetParameterExpandedCommandText()),
                    CommandExecuted = _ => { },
                };
                using var raw = new TestConnection(true);
                using var rawTransaction = new TestTransaction(raw, IsolationLevel.ReadCommitted);
                using var inner = new TestCommand();
                using var command = new TracingCommand(inner, new TracingContext(handler, ParameterBindingMode.Positional, isParameterValidationEnabled: true), null);
                TracingConnection wrapper;
                if (throughTransaction)
                {
                    command.Transaction = rawTransaction;
                    wrapper = Assert.IsType<TracingConnection>(command.Transaction!.Connection);
                }
                else
                {
                    command.Connection = raw;
                    wrapper = Assert.IsType<TracingConnection>(command.Connection);
                }
                using (wrapper)
                using (var child = wrapper.CreateCommand())
                {
                    child.CommandType = CommandType.Text;
                    child.CommandText = "SELECT ?";
                    child.Parameters.Add(new TestParameter { ParameterName = "", Value = 42, DbType = DbType.Int32 });
                    child.ExecuteNonQuery();
                }
                Assert.Equal(new[] { "SELECT 42" }, texts);
            }
        }

        [Fact]
        public void PropertiesAndOperationsAreForwarded()
        {
            using var inner = new TestCommand();
            using var command = new TracingCommand(inner, new TestTraceHandler());

            command.CommandText = "SELECT 1";
            Assert.Equal("SELECT 1", inner.CommandText);
            inner.CommandText = "SELECT 2";
            Assert.Equal("SELECT 2", command.CommandText);
            command.CommandTimeout = 42;
            Assert.Equal(42, inner.CommandTimeout);
            inner.CommandTimeout = 17;
            Assert.Equal(17, command.CommandTimeout);
            command.CommandType = CommandType.StoredProcedure;
            Assert.Equal(CommandType.StoredProcedure, inner.CommandType);
            inner.CommandType = CommandType.TableDirect;
            Assert.Equal(CommandType.TableDirect, command.CommandType);
            command.DesignTimeVisible = true;
            Assert.True(inner.DesignTimeVisible);
            inner.DesignTimeVisible = false;
            Assert.False(command.DesignTimeVisible);
            command.UpdatedRowSource = UpdateRowSource.FirstReturnedRecord;
            Assert.Equal(UpdateRowSource.FirstReturnedRecord, inner.UpdatedRowSource);
            inner.UpdatedRowSource = UpdateRowSource.OutputParameters;
            Assert.Equal(UpdateRowSource.OutputParameters, command.UpdatedRowSource);

            Assert.Same(inner.Parameters, command.Parameters);
            Assert.IsType<TestParameter>(command.CreateParameter());
            command.Cancel();
            command.Prepare();
            Assert.Equal(1, inner.CancelCount);
            Assert.Equal(1, inner.PrepareCount);
        }

#if LIBRARY_NET
        [Fact]
        public async Task PrepareAsyncIsForwarded()
        {
            await using var inner = new TestCommand();
            await using var command = new TracingCommand(inner, new TestTraceHandler());
            await command.PrepareAsync(TestContext.Current.CancellationToken);
            Assert.Equal(1, inner.PrepareAsyncCount);
            Assert.Equal(0, inner.PrepareCount);
            Assert.Equal(TestContext.Current.CancellationToken, inner.PrepareCancellationToken);
        }
#endif

        [Fact]
        public void SetTracingConnection()
        {
            var traceHandler = new TestTraceHandler();
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, traceHandler);
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler);
            Assert.Null(tracingCommand.Connection);
            Assert.Null(cmd.Connection);
            tracingCommand.Connection = tracingConnection;
            Assert.Equal(tracingConnection, tracingCommand.Connection);
            Assert.Equal(cnn, cmd.Connection);
        }

        [Fact]
        public void SetConnection()
        {
            var traceHandler = new TestTraceHandler();
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, traceHandler);
            using var cnn = new TestConnection();
            Assert.Null(tracingCommand.Connection);
            Assert.Null(cmd.Connection);
            tracingCommand.Connection = cnn;
            using var tracingConnection = Assert.IsType<TracingConnection>(tracingCommand.Connection);
            Assert.Equal(cnn, tracingConnection.InnerConnection);
            Assert.Equal(cnn, cmd.Connection);
            var th = tracingCommand.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler");
            Assert.Equal(traceHandler, th);

            var factory = tracingConnection.GetPrivateFieldValue<TracingProviderFactory>("_factory");
            Assert.Null(factory);
            var pi = tracingConnection.GetType().GetProperty("DbProviderFactory", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            factory = pi?.GetValue(tracingConnection, null) as TracingProviderFactory;
            Assert.NotNull(factory);
            factory = tracingConnection.GetPrivateFieldValue<TracingProviderFactory>("_factory");
            Assert.NotNull(factory);

            tracingCommand.Connection = null;
            Assert.Null(tracingCommand.Connection);
            Assert.Null(cmd.Connection);
        }

        [Fact]
        public void DisposingRawConnectionDoesNotReportWrappedConnectionLeak()
        {
            foreach (var throughTransaction in new[] { false, true })
            {
                int connectionLeaks = 0;
                var handler = new TestTraceHandler
                {
                    DisposeLeakDetected = info =>
                    {
                        if (info.Kind == DbObjectKind.Connection)
                            Interlocked.Increment(ref connectionLeaks);
                    },
                };
                var wrapper = CreateReleasedConnectionWrapper(handler, throughTransaction);

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                Assert.False(wrapper.IsAlive);
                Assert.Equal(0, connectionLeaks);
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static WeakReference CreateReleasedConnectionWrapper(TestTraceHandler handler, bool throughTransaction)
        {
            using var connection = new TestConnection();
            using var transaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var innerCommand = new TestCommand();
            using var command = new TracingCommand(innerCommand, handler);
            TracingConnection wrapper;
            if (throughTransaction)
            {
                command.Transaction = transaction;
                var tracingTransaction = Assert.IsType<TracingTransaction>(command.Transaction);
                wrapper = Assert.IsType<TracingConnection>(tracingTransaction.Connection);
                command.Transaction = null;
            }
            else
            {
                command.Connection = connection;
                wrapper = Assert.IsType<TracingConnection>(command.Connection);
                command.Connection = null;
            }
            Assert.Same(connection, wrapper.InnerConnection);
            connection.Dispose();
            Assert.True(connection.IsDisposed);
            return new WeakReference(wrapper);
        }

        [Fact]
        public void SetTransaction()
        {
            var traceHandler = new TestTraceHandler
            {
                BeginTransaction = (info) => { },
            };
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, traceHandler);
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler);
            using var trans = new TestTransaction(cnn, IsolationLevel.Chaos);
            using var tracingTrans = new TracingTransaction(trans, new TracingContext(traceHandler), null, tracingConnection);
            Assert.Null(tracingCommand.Transaction);
            Assert.Null(cmd.Transaction);
            tracingCommand.Transaction = tracingTrans;
            Assert.Equal(tracingTrans, tracingCommand.Transaction);
            Assert.Equal(trans, cmd.Transaction);
        }

        [Fact]
        public void RejectedConnectionAndTransactionPreservePreviousValues()
        {
            var handler = new TestTraceHandler { BeginTransaction = _ => { } };
            using var inner = new TestCommand();
            using var command = new TracingCommand(inner, handler);
            using var connection = new TestConnection();
            using var otherConnection = new TestConnection();
            using var tracingConnection = new TracingConnection(connection, handler);
            using var otherTracingConnection = new TracingConnection(otherConnection, handler);
            using var transaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var otherTransaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var tracingTransaction = new TracingTransaction(transaction, new TracingContext(handler), null, tracingConnection);
            using var otherTracingTransaction = new TracingTransaction(otherTransaction, new TracingContext(handler), null, tracingConnection);
            command.Connection = tracingConnection;
            command.Transaction = tracingTransaction;

            var error = new InvalidOperationException("rejected");
            inner.SettingConnection = _ => throw error;
            foreach (var candidate in new DbConnection?[] { otherTracingConnection, otherConnection, null })
            {
                Assert.Same(error, Assert.Throws<InvalidOperationException>(() => command.Connection = candidate));
                Assert.Same(tracingConnection, command.Connection);
                Assert.Same(connection, inner.Connection);
            }
            inner.SettingConnection = null;

            inner.SettingTransaction = _ => throw error;
            foreach (var candidate in new DbTransaction?[] { otherTracingTransaction, otherTransaction, null })
            {
                Assert.Same(error, Assert.Throws<InvalidOperationException>(() => command.Transaction = candidate));
                Assert.Same(tracingTransaction, command.Transaction);
                Assert.Same(transaction, inner.Transaction);
            }
            inner.SettingTransaction = null;
        }

        [Fact]
        public void WrapperPreparationFailurePreservesPreviousValues()
        {
            var error = new InvalidOperationException("preparation failure");
            var handler = new TestTraceHandler { BeginTransaction = _ => { }, ConnectionOpened = _ => throw error };
            using var inner = new TestCommand();
            int stopwatchCalls = 0;
            using var command = new TracingCommand(inner, handler, stopwatchFactory: () =>
            {
                if (stopwatchCalls++ == 0)
                    return SystemStopwatch.Factory();
                throw error;
            });
            using var connection = new TestConnection();
            using var otherConnection = new TestConnection(true);
            using var tracingConnection = new TracingConnection(connection, handler);
            using var transaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var otherTransaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var tracingTransaction = new TracingTransaction(transaction, new TracingContext(handler), null, tracingConnection);
            command.Connection = tracingConnection;
            command.Transaction = tracingTransaction;

            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => command.Connection = otherConnection));
            Assert.Same(tracingConnection, command.Connection);
            Assert.Same(connection, inner.Connection);
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => command.Transaction = otherTransaction));
            Assert.Same(tracingTransaction, command.Transaction);
            Assert.Same(transaction, inner.Transaction);
        }

        [Fact]
        public void SetUnwrappedTransaction()
        {
            int beginCount = 0;
            var traceHandler = new TestTraceHandler
            {
                BeginTransaction = _ => beginCount++,
            };
            using var cmd = new TestCommand();
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler);
            using var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection);
            tracingCommand.Connection = tracingConnection;
            Assert.Same(cnn, cmd.Connection);
            Assert.Null(tracingCommand.Transaction);
            Assert.Null(cmd.Transaction);

            var transaction = new TestTransaction(cnn, IsolationLevel.Chaos);
            tracingCommand.Transaction = transaction;
            var tracingTransaction = Assert.IsType<TracingTransaction>(tracingCommand.Transaction);
            Assert.Same(transaction, tracingTransaction.InnerTransaction);
            Assert.Same(transaction, cmd.Transaction);
            Assert.Equal(0, beginCount);

            tracingCommand.Transaction = null;
            Assert.Null(tracingCommand.Transaction);
            Assert.Null(cmd.Transaction);
            tracingTransaction.Dispose();
        }

        [Fact]
        public void DisposingRawTransactionDoesNotReportWrappedTransactionLeak()
        {
            int transactionLeaks = 0;
            var handler = new TestTraceHandler
            {
                DisposeLeakDetected = info =>
                {
                    if (info.Kind == DbObjectKind.Transaction)
                        Interlocked.Increment(ref transactionLeaks);
                },
            };
            var wrapper = CreateReleasedTransactionWrapper(handler);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.False(wrapper.IsAlive);
            Assert.Equal(0, transactionLeaks);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static WeakReference CreateReleasedTransactionWrapper(TestTraceHandler handler)
        {
            using var connection = new TestConnection();
            using var tracingConnection = new TracingConnection(connection, handler);
            using var innerCommand = new TestCommand();
            using var command = new TracingCommand(innerCommand, handler, tracingConnection);
            using var transaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            command.Connection = tracingConnection;
            command.Transaction = transaction;
            var wrapper = Assert.IsType<TracingTransaction>(command.Transaction);
            Assert.Same(transaction, innerCommand.Transaction);
            command.Transaction = null;
            return new WeakReference(wrapper);
        }

        [Fact]
        public void SetTransactionWithoutConnection()
        {
            TransactionInfo? begun = null;
            var traceHandler = new TestTraceHandler { BeginTransaction = info => begun = info };
            using var connection = new TestConnection();
            using var tracingConnection = new TracingConnection(connection, traceHandler);
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection);
            tracingCommand.Connection = tracingConnection;
            using var transaction = new DetachedTestTransaction(connection);

            tracingCommand.Transaction = transaction;
            using var wrapped = Assert.IsType<TracingTransaction>(tracingCommand.Transaction);
            Assert.Same(transaction, wrapped.InnerTransaction);
            Assert.Same(transaction, cmd.Transaction);
            Assert.Null(wrapped.Connection);
            //Assert.Null(wrapped.Info.ConnectionInfo);
            Assert.Null(begun);
            Assert.Same(tracingConnection, tracingCommand.Connection);
            Assert.Same(connection, cmd.Connection);
        }

        [Fact]
        public void CompletedTransactionIsNotUsedForExecution()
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
            using var inner = new TestCommand();
            using var command = new TracingCommand(inner, handler, tracingConnection) { Connection = tracingConnection, Transaction = transaction };
            command.ExecuteNonQuery();
            transaction.Commit();

            // Npgsql のように、完了したトランザクションが内部のコマンドに残る場合も、実行には使われない。
            Assert.Same(transaction, command.Transaction);
            command.ExecuteNonQuery();

            // SqlClient のように、内部のコマンドが完了したトランザクションを null に戻した場合は、ラッパーも null を返す。
            inner.Transaction = null;
            Assert.Null(command.Transaction);
            command.ExecuteNonQuery();

            Assert.Equal(new TransactionInfo?[] { transaction.Info, null, null }, transactionInfos);
        }

        [Fact]
        public void TransactionRolledBackByCloseIsNotUsedForExecution()
        {
            var transactionInfos = new List<TransactionInfo?>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                BeginTransaction = _ => { },
                CommandExecuting = info => transactionInfos.Add(info.TransactionInfo),
                CommandExecuted = _ => { },
            };
            using var connection = new TestConnection(true) { ConnectionString = "test" };
            using var tracingConnection = new TracingConnection(connection, handler);
            using var innerTransaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var transaction = new TracingTransaction(innerTransaction, new TracingContext(handler), null, tracingConnection);
            using var inner = new TestCommand();
            using var command = new TracingCommand(inner, handler, tracingConnection) { Connection = tracingConnection, Transaction = transaction };
            command.ExecuteNonQuery();

            // 接続の Close で暗黙にロールバックされたトランザクションは、内部のコマンドに残っていても実行には使われない。
            tracingConnection.Close();
            tracingConnection.Open();
            command.ExecuteNonQuery();

            Assert.Equal(new TransactionInfo?[] { transaction.Info, null }, transactionInfos);
        }

        private const string TestCommandText = "SELECT @P1, @P2 ";

        // Release ビルドでインライン化によりフレームが消えないようにする。
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
        private static TracingCommand CreateCommandForTest(TracingConnection tracingConnection)
        {
            var tracingCommand = (TracingCommand)tracingConnection.CreateCommand();
            tracingCommand.CommandText = TestCommandText;
            tracingCommand.CommandType = CommandType.Text;
            tracingCommand.Parameters.Add(new TestParameter { ParameterName = "@P1", Value = "value1" });
            tracingCommand.Parameters.Add(new TestParameter { ParameterName = "@P2", Value = "value2" });
            return tracingCommand;
        }

        private static void CheckCommandExecutionInfo(CommandExecutionInfo info)
        {
            Assert.Equal(CommandType.Text, info.CommandType);
            Assert.Equal(TestCommandText, info.CommandText);
            Assert.False(info.IsInBatch);
            Assert.Null(info.BatchExecutionId);

            Assert.Equal("SELECT 'value1', 'value2' ", info.GetParameterExpandedCommandText());
            var parameters = info.GetParameters().ToList();
            Assert.Equal(2, parameters.Count);
            Assert.Equal("@P1", parameters[0].ParameterName);
            Assert.Equal("value1", parameters[0].Value);
            Assert.Equal("@P2", parameters[1].ParameterName);
            Assert.Equal("value2", parameters[1].Value);
        }

        private static void CheckExecutingInfo(CommandExecutionInfo info, Guid id, Guid executionId, Guid connectionId, string executionMethodName)
        {
            Assert.Equal(DbObjectKind.Command, info.CommandInfo.Kind);
            Assert.Equal(id, info.CommandInfo.Id);
            Assert.Equal(connectionId, info.ConnectionInfo?.ConnectionId);
            Assert.NotEqual(executionId, info.ExecutionId);
            Assert.Equal(nameof(TracingCommandTest), info.CommandInfo.CreationMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(CreateCommandForTest), info.CommandInfo.CreationMethod?.Name);
            Assert.Equal(executionMethodName, info.ExecutionMethodName);

            CheckCommandExecutionInfo(info);

            Assert.Equal(TimeSpan.Zero, info.Duration);
            Assert.Equal(0, info.RecordsAffected);
            Assert.Null(info.Exception);
        }

        private sealed class CommandStopwatches
        {
            private TestStopwatch? _latest;
            private TestStopwatch? _execution;

            public IStopwatch Create() => _latest = new TestStopwatch();

            public void CaptureExecution(CommandExecutionInfo info)
            {
                Assert.NotNull(_latest);
                Assert.NotSame(_execution, _latest);
                _execution = _latest;
                _execution!.Advance(TimeSpan.FromMilliseconds(10));
                Assert.Equal(TimeSpan.Zero, info.Duration);
            }

            public void AdvanceExecution(int milliseconds)
            {
                Assert.NotNull(_execution);
                _execution!.Advance(TimeSpan.FromMilliseconds(milliseconds));
            }

            public void CheckStopped(CommandExecutionInfo info, int milliseconds)
            {
                var expected = TimeSpan.FromMilliseconds(milliseconds);
                Assert.Equal(expected, info.Duration);
                AdvanceExecution(50);
                Assert.Equal(expected, info.Duration);
            }
        }

        private static void CheckExecutedInfo(CommandExecutionInfo info, Guid id, Guid executionId, Guid connectionId, int delay, int recordsAffected, CommandStopwatches stopwatches)
        {
            Assert.Equal(id, info.CommandInfo.Id);
            Assert.Equal(executionId, info.ExecutionId);
            Assert.Equal(connectionId, info.ConnectionInfo?.ConnectionId);
            stopwatches.CheckStopped(info, delay);
            Assert.Equal(recordsAffected, info.RecordsAffected);
            Assert.Null(info.Exception);
        }

        [Fact]
        public void ExecuteNonQueryTest()
        {
            int delay = 500;
            var stopwatches = new CommandStopwatches();
            int executingCount = 0, executedCount = 0;
            Guid id = default, executionId = default, connectionId = default;
            int recordsAffected = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) =>
                {
                    connectionId = info.ConnectionId;
                },
                ConnectionClosed = (_) => { },
                CommandExecuting = (info) =>
                {
                    stopwatches.CaptureExecution(info);
                    CheckExecutingInfo(info, id, executionId, connectionId, "ExecuteNonQuery");
                    Assert.Equal(nameof(TracingCommandTest), info.CallerMethod?.DeclaringType?.Name);
                    Assert.Equal(nameof(ExecuteNonQueryTest), info.CallerMethod?.Name);

                    executionId = info.ExecutionId;
                    executingCount++;
                },
                CommandExecuted = (info) =>
                {
                    CheckExecutedInfo(info, id, executionId, connectionId, delay, recordsAffected, stopwatches);
                    executedCount++;
                },
            };
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler, stopwatches.Create);
            using var tracingCommand = CreateCommandForTest(tracingConnection);
            var cmd = (TestCommand)tracingCommand.GetInnerCommand();
            id = tracingCommand.GetPrivateFieldValue<CommandInfo>("_info")?.Id ?? default;
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            cmd.ExecuteAction = () => stopwatches.AdvanceExecution(delay);

            Assert.Equal(0, executingCount);
            Assert.Equal(0, executedCount);
            for (int i = 1; i <= 3; i++)
            {
                cmd.ExecuteNonQueryResult = recordsAffected = 42 * i;
                var result = tracingCommand.ExecuteNonQuery();
                Assert.Equal(i, executingCount);
                Assert.Equal(i, executedCount);
                Assert.Equal(recordsAffected, result);
            }
        }

        [Fact]
#if !NET35
        public async Task ExecuteNonQueryAsyncTest()
        {
            int delay = 600;
            var stopwatches = new CommandStopwatches();
            int executingCount = 0, executedCount = 0;
            Guid id = default, executionId = default, connectionId = default;
            int recordsAffected = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) =>
                {
                    connectionId = info.ConnectionId;
                },
                ConnectionClosed = (_) => { },
                CommandExecuting = (info) =>
                {
                    stopwatches.CaptureExecution(info);
                    CheckExecutingInfo(info, id, executionId, connectionId, "ExecuteNonQueryAsync");
                    var fullName = info.CallerMethod?.DeclaringType?.FullName;
                    Assert.True(fullName?.Contains(nameof(TracingCommandTest)) ?? false);
                    Assert.True(fullName?.Contains(nameof(ExecuteNonQueryAsyncTest)) ?? false);

                    executionId = info.ExecutionId;
                    executingCount++;
                },
                CommandExecuted = (info) =>
                {
                    CheckExecutedInfo(info, id, executionId, connectionId, delay, recordsAffected, stopwatches);
                    executedCount++;
                },
            };
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler, stopwatches.Create);
            using var tracingCommand = CreateCommandForTest(tracingConnection);
            var cmd = (TestCommand)tracingCommand.GetInnerCommand();
            id = tracingCommand.GetPrivateFieldValue<CommandInfo>("_info")?.Id ?? default;
            tracingConnection.ConnectionString = "test";
            await tracingConnection.OpenAsync(TestContext.Current.CancellationToken);
            cmd.ExecuteAction = () => stopwatches.AdvanceExecution(delay);

            Assert.Equal(0, executingCount);
            Assert.Equal(0, executedCount);
            for (int i = 1; i <= 3; i++)
            {
                cmd.ExecuteNonQueryResult = recordsAffected = 42 * i;
                var result = await tracingCommand.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
                Assert.Equal(i, executingCount);
                Assert.Equal(i, executedCount);
                Assert.Equal(recordsAffected, result);
            }
        }
#else
        public void ExecuteNonQueryAsyncTest() { }
#endif

        [Fact]
        public void ExecuteScalarTest()
        {
            int delay = 700;
            var stopwatches = new CommandStopwatches();
            int executingCount = 0, executedCount = 0;
            Guid id = default, executionId = default, connectionId = default;
            object? resultValue;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) =>
                {
                    connectionId = info.ConnectionId;
                },
                ConnectionClosed = (_) => { },
                CommandExecuting = (info) =>
                {
                    stopwatches.CaptureExecution(info);
                    CheckExecutingInfo(info, id, executionId, connectionId, "ExecuteScalar");
                    Assert.Equal(nameof(TracingCommandTest), info.CallerMethod?.DeclaringType?.Name);
                    Assert.Equal(nameof(ExecuteScalarTest), info.CallerMethod?.Name);

                    executionId = info.ExecutionId;
                    executingCount++;
                },
                CommandExecuted = (info) =>
                {
                    CheckExecutedInfo(info, id, executionId, connectionId, delay, 0, stopwatches);
                    executedCount++;
                },
            };
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler, stopwatches.Create);
            using var tracingCommand = CreateCommandForTest(tracingConnection);
            var cmd = (TestCommand)tracingCommand.GetInnerCommand();
            id = tracingCommand.GetPrivateFieldValue<CommandInfo>("_info")?.Id ?? default;
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            cmd.ExecuteAction = () => stopwatches.AdvanceExecution(delay);

            Assert.Equal(0, executingCount);
            Assert.Equal(0, executedCount);
            for (int i = 1; i <= 3; i++)
            {
                cmd.ExecuteScalarResult = resultValue = new object();
                var result = tracingCommand.ExecuteScalar();
                Assert.Equal(i, executingCount);
                Assert.Equal(i, executedCount);
                Assert.Equal(resultValue, result);
            }
        }

        [Fact]
#if !NET35
        public async Task ExecuteScalarAsyncTest()
        {
            int delay = 800;
            var stopwatches = new CommandStopwatches();
            int executingCount = 0, executedCount = 0;
            Guid id = default, executionId = default, connectionId = default;
            object? resultValue;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) =>
                {
                    connectionId = info.ConnectionId;
                },
                ConnectionClosed = (_) => { },
                CommandExecuting = (info) =>
                {
                    stopwatches.CaptureExecution(info);
                    CheckExecutingInfo(info, id, executionId, connectionId, "ExecuteScalarAsync");
                    var fullName = info.CallerMethod?.DeclaringType?.FullName;
                    Assert.True(fullName?.Contains(nameof(TracingCommandTest)) ?? false);
                    Assert.True(fullName?.Contains(nameof(ExecuteScalarAsyncTest)) ?? false);

                    executionId = info.ExecutionId;
                    executingCount++;
                },
                CommandExecuted = (info) =>
                {
                    CheckExecutedInfo(info, id, executionId, connectionId, delay, 0, stopwatches);
                    executedCount++;
                },
            };
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler, stopwatches.Create);
            using var tracingCommand = CreateCommandForTest(tracingConnection);
            var cmd = (TestCommand)tracingCommand.GetInnerCommand();
            id = tracingCommand.GetPrivateFieldValue<CommandInfo>("_info")?.Id ?? default;
            tracingConnection.ConnectionString = "test";
            await tracingConnection.OpenAsync(TestContext.Current.CancellationToken);
            cmd.ExecuteAction = () => stopwatches.AdvanceExecution(delay);

            Assert.Equal(0, executingCount);
            Assert.Equal(0, executedCount);
            for (int i = 1; i <= 3; i++)
            {
                cmd.ExecuteScalarResult = resultValue = new object();
                var result = await tracingCommand.ExecuteScalarAsync(TestContext.Current.CancellationToken);
                Assert.Equal(i, executingCount);
                Assert.Equal(i, executedCount);
                Assert.Equal(resultValue, result);
            }
        }
#else
        public void ExecuteScalarAsyncTest() { }
#endif

        [Fact]
        public void ExecuteReaderTest()
        {
            int delay = 900;
            var stopwatches = new CommandStopwatches();
            int executingCount = 0, executedCount = 0;
            Guid id = default, executionId = default, connectionId = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) =>
                {
                    connectionId = info.ConnectionId;
                },
                ConnectionClosed = (_) => { },
                CommandExecuting = (info) =>
                {
                    stopwatches.CaptureExecution(info);
                    CheckExecutingInfo(info, id, executionId, connectionId, "ExecuteDbDataReader");
                    Assert.Equal(nameof(TracingCommandTest), info.CallerMethod?.DeclaringType?.Name);
                    Assert.Equal(nameof(ExecuteReaderTest), info.CallerMethod?.Name);

                    executionId = info.ExecutionId;
                    executingCount++;
                },
                CommandExecuted = (info) =>
                {
                    CheckExecutedInfo(info, id, executionId, connectionId, delay, 0, stopwatches);
                    executedCount++;
                },
                DataReaderClosed = (_) => { },
            };
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler, stopwatches.Create);
            using var tracingCommand = CreateCommandForTest(tracingConnection);
            var cmd = (TestCommand)tracingCommand.GetInnerCommand();
            id = tracingCommand.GetPrivateFieldValue<CommandInfo>("_info")?.Id ?? default;
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            cmd.ExecuteAction = () => stopwatches.AdvanceExecution(delay);

            Assert.Equal(0, executingCount);
            Assert.Equal(0, executedCount);
            for (int i = 1; i <= 3; i++)
            {
                using var result = tracingCommand.ExecuteReader();
                Assert.Equal(i, executingCount);
                Assert.Equal(i, executedCount);
                var tracingDataReader = Assert.IsType<TracingDataReader>(result);
                var innerDataReader = tracingDataReader.GetPrivateFieldValue<DbDataReader>("_innerReader");
                Assert.IsType<TestDataReader>(innerDataReader);
            }
        }

        [Fact]
#if !NET35
        public async Task ExecuteReaderAsyncTest()
        {
            int delay = 1000;
            var stopwatches = new CommandStopwatches();
            int executingCount = 0, executedCount = 0;
            Guid id = default, executionId = default, connectionId = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) =>
                {
                    connectionId = info.ConnectionId;
                },
                ConnectionClosed = (_) => { },
                CommandExecuting = (info) =>
                {
                    stopwatches.CaptureExecution(info);
                    CheckExecutingInfo(info, id, executionId, connectionId, "ExecuteDbDataReaderAsync");
                    var fullName = info.CallerMethod?.DeclaringType?.FullName;
                    Assert.True(fullName?.Contains(nameof(TracingCommandTest)) ?? false);
                    Assert.True(fullName?.Contains(nameof(ExecuteReaderAsyncTest)) ?? false);

                    executionId = info.ExecutionId;
                    executingCount++;
                },
                CommandExecuted = (info) =>
                {
                    CheckExecutedInfo(info, id, executionId, connectionId, delay, 0, stopwatches);
                    executedCount++;
                },
                DataReaderClosed = (_) => { },
            };
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler, stopwatches.Create);
            using var tracingCommand = CreateCommandForTest(tracingConnection);
            var cmd = (TestCommand)tracingCommand.GetInnerCommand();
            id = tracingCommand.GetPrivateFieldValue<CommandInfo>("_info")?.Id ?? default;
            tracingConnection.ConnectionString = "test";
            await tracingConnection.OpenAsync(TestContext.Current.CancellationToken);
            cmd.ExecuteAction = () => stopwatches.AdvanceExecution(delay);

            Assert.Equal(0, executingCount);
            Assert.Equal(0, executedCount);
            for (int i = 1; i <= 3; i++)
            {
                using var result = await tracingCommand.ExecuteReaderAsync(TestContext.Current.CancellationToken);
                Assert.Equal(i, executingCount);
                Assert.Equal(i, executedCount);
                var tracingDataReader = Assert.IsType<TracingDataReader>(result);
                var innerDataReader = tracingDataReader.GetPrivateFieldValue<DbDataReader>("_innerReader");
                Assert.IsType<TestDataReader>(innerDataReader);
            }
        }
#else
        public void ExecuteReaderAsyncTest() { }
#endif

        [Fact]
#if !NET35
        public async Task ExecuteReaderAsyncCapturesCreationMethodBeforeAwait()
        {
            // 内部のコマンドの ExecuteReaderAsync が中断しても、await の前に取得した呼び出し元になる。
            DataReaderInfo? readerInfo = null;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                DataReaderClosed = info => readerInfo = info,
            };
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler);
            using var tracingCommand = tracingConnection.CreateCommand();
            ((TestCommand)((TracingCommand)tracingCommand).GetInnerCommand()).DelaysExecuteReaderAsync = true;
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            using (var reader = await tracingCommand.ExecuteReaderAsync(TestContext.Current.CancellationToken))
                reader.Close();
            var fullName = readerInfo?.CreationMethod?.DeclaringType?.FullName;
            Assert.True(fullName?.Contains(nameof(TracingCommandTest)) ?? false, fullName ?? "(null)");
            Assert.True(fullName?.Contains(nameof(ExecuteReaderAsyncCapturesCreationMethodBeforeAwait)) ?? false, fullName ?? "(null)");
        }
#else
        public void ExecuteReaderAsyncCapturesCreationMethodBeforeAwait() { }
#endif

        // Release ビルドでインライン化や末尾呼び出しの最適化によりフレームが消えないようにする。
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
        private static void ExecuteForExceptionTest<TResult>(Func<TResult> func) => func();
#if !NET35
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
        private static async Task ExecuteForExceptionTest<TResult>(Func<Task<TResult>> func) => await func();
#endif

        [Fact]
#if NET35
        public void CommandExceptionTest()
#else
        public async Task CommandExceptionTest()
#endif
        {
            int delay = 100;
            var stopwatches = new CommandStopwatches();
            int executingCount = 0, exceptionCount = 0;
            Guid id = default, executionId = default, connectionId = default;
            Exception? exception = null;
            string? executionMethodName = null;
            CommandExecutionInfo? executionInfo = null;
            bool isAsync = false;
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
                CommandExecuting = (info) =>
                {
                    stopwatches.CaptureExecution(info);
                    executionId = info.ExecutionId;
                    executingCount++;
                },
                CommandException = (info) =>
                {
                    Assert.Equal(DbObjectKind.Command, info.CommandInfo.Kind);
                    Assert.Equal(id, info.CommandInfo.Id);
                    Assert.Equal(executionId, info.ExecutionId);
                    Assert.Equal(connectionId, info.ConnectionInfo?.ConnectionId);

                    Assert.Equal(nameof(TracingCommandTest), info.CommandInfo.CreationMethod?.DeclaringType?.Name);
                    Assert.Equal(nameof(CreateCommandForTest), info.CommandInfo.CreationMethod?.Name);
                    if (!isAsync)
                    {
                        Assert.Equal(nameof(TracingCommandTest), info.CallerMethod?.DeclaringType?.Name);
                        Assert.Equal(nameof(ExecuteForExceptionTest), info.CallerMethod?.Name);
                    }
                    else
                    {
                        var fullName = info.CallerMethod?.DeclaringType?.FullName;
                        Assert.True(fullName?.Contains(nameof(TracingCommandTest)) ?? false);
                        Assert.True(fullName?.Contains(nameof(ExecuteForExceptionTest)) ?? false);
                    }
                    Assert.Equal(executionMethodName, info.ExecutionMethodName);

                    CheckCommandExecutionInfo(info);

                    stopwatches.CheckStopped(info, delay);
                    Assert.Equal(0, info.RecordsAffected);

                    Assert.Equal(exception, info.Exception);
                    executionInfo = info;

                    exceptionCount++;
                },
            };
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler, stopwatches.Create);
            using var tracingCommand = CreateCommandForTest(tracingConnection);
            var cmd = (TestCommand)tracingCommand.GetInnerCommand();
            id = tracingCommand.GetPrivateFieldValue<CommandInfo>("_info")?.Id ?? default;
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            cmd.ExecuteAction = () => stopwatches.AdvanceExecution(delay);

            Assert.Equal(0, executingCount);
            Assert.Equal(0, exceptionCount);

            executionMethodName = "ExecuteNonQuery";
            cmd.ThrowException = exception = new Exception(executionMethodName);
            Assert.Throws<Exception>(() => ExecuteForExceptionTest(tracingCommand.ExecuteNonQuery));
            Assert.Equal(1, executingCount);
            Assert.Equal(1, exceptionCount);
            CheckCommandExecutionInfoIsDisposed();

            executionMethodName = "ExecuteScalar";
            cmd.ThrowException = exception = new Exception(executionMethodName);
            Assert.Throws<Exception>(() => ExecuteForExceptionTest(tracingCommand.ExecuteScalar));
            Assert.Equal(2, executingCount);
            Assert.Equal(2, exceptionCount);
            CheckCommandExecutionInfoIsDisposed();

            executionMethodName = "ExecuteDbDataReader";
            cmd.ThrowException = exception = new Exception(executionMethodName);
            Assert.Throws<Exception>(() => ExecuteForExceptionTest(tracingCommand.ExecuteReader));
            Assert.Equal(3, executingCount);
            Assert.Equal(3, exceptionCount);
            CheckCommandExecutionInfoIsDisposed();

#if !NET35
            isAsync = true;
            executionMethodName = "ExecuteNonQueryAsync";
            cmd.ThrowException = exception = new Exception(executionMethodName);
            await Assert.ThrowsAsync<Exception>(async () => await ExecuteForExceptionTest(tracingCommand.ExecuteNonQueryAsync));
            Assert.Equal(4, executingCount);
            Assert.Equal(4, exceptionCount);
            CheckCommandExecutionInfoIsDisposed();

            executionMethodName = "ExecuteScalarAsync";
            cmd.ThrowException = exception = new Exception(executionMethodName);
            await Assert.ThrowsAsync<Exception>(async () => await ExecuteForExceptionTest(tracingCommand.ExecuteScalarAsync));
            Assert.Equal(5, executingCount);
            Assert.Equal(5, exceptionCount);
            CheckCommandExecutionInfoIsDisposed();

            executionMethodName = "ExecuteDbDataReaderAsync";
            cmd.ThrowException = exception = new Exception(executionMethodName);
            await Assert.ThrowsAsync<Exception>(async () => await ExecuteForExceptionTest(tracingCommand.ExecuteReaderAsync));
            Assert.Equal(6, executingCount);
            Assert.Equal(6, exceptionCount);
            CheckCommandExecutionInfoIsDisposed();
#endif
        }

        [Fact]
#if NET35
        public void CommandExceptionHandlerExceptionDoesNotReplaceOriginalException()
#else
        public async Task CommandExceptionHandlerExceptionDoesNotReplaceOriginalException()
#endif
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
            var error = new NotSupportedException("execution failure");
            using var inner = new TestCommand { Connection = connection, CommandText = "SELECT 1", ThrowException = error };
            using var command = new TracingCommand(inner, handler);

            // ハンドラーの例外は無視され、元の例外が throw される。
            Assert.Same(error, Assert.Throws<NotSupportedException>(() => command.ExecuteNonQuery()));
            Assert.Same(error, Assert.Throws<NotSupportedException>(() => command.ExecuteScalar()));
            Assert.Same(error, Assert.Throws<NotSupportedException>(() => command.ExecuteReader()));
#if !NET35
            Assert.Same(error, await Assert.ThrowsAsync<NotSupportedException>(() => command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken)));
            Assert.Same(error, await Assert.ThrowsAsync<NotSupportedException>(() => command.ExecuteScalarAsync(TestContext.Current.CancellationToken)));
            Assert.Same(error, await Assert.ThrowsAsync<NotSupportedException>(() => command.ExecuteReaderAsync(TestContext.Current.CancellationToken)));
            Assert.Equal(6, exceptionCount);
#else
            Assert.Equal(3, exceptionCount);
#endif
        }

        [Fact]
#if NET35
        public void InnerReaderIsDisposedWhenCommandExecutedHandlerThrows()
#else
        public async Task InnerReaderIsDisposedWhenCommandExecutedHandlerThrows()
#endif
        {
            var handlerError = new InvalidOperationException("handler failure");
            var handler = new TestTraceHandler { CommandExecuting = _ => { }, CommandExecuted = _ => throw handlerError };
            using var connection = new TestConnection(true);
            using var table = new DataTable();
            using var inner = new TestCommand { Connection = connection, CommandText = "SELECT 1", ExecuteReaderDataTable = table };
            using var command = new TracingCommand(inner, handler);

            // DataReader は呼び出し元に返らないため、内部の DataReader が破棄される。
            Assert.Same(handlerError, Assert.Throws<InvalidOperationException>(() => command.ExecuteReader()));
            Assert.True(inner.LastReader!.IsDisposed);
#if !NET35
            var firstReader = inner.LastReader;
            Assert.Same(handlerError, await Assert.ThrowsAsync<InvalidOperationException>(() => command.ExecuteReaderAsync(TestContext.Current.CancellationToken)));
            Assert.NotSame(firstReader, inner.LastReader);
            Assert.True(inner.LastReader!.IsDisposed);
#endif
        }

        [Fact]
#if NET35
        public void HandlerExceptionIsKeptWhenInnerReaderDisposeThrows()
#else
        public async Task HandlerExceptionIsKeptWhenInnerReaderDisposeThrows()
#endif
        {
            var handlerError = new InvalidOperationException("handler failure");
            var handler = new TestTraceHandler { CommandExecuting = _ => { }, CommandExecuted = _ => throw handlerError };
            using var connection = new TestConnection(true);
            using var table = new DataTable();
            using var inner = new TestCommand
            {
                Connection = connection,
                CommandText = "SELECT 1",
                ExecuteReaderDataTable = table,
                ReaderDisposeException = new NotSupportedException("dispose failure"),
            };
            using var command = new TracingCommand(inner, handler);

            // 破棄時の例外は無視され、きっかけとなったハンドラーの例外が throw される。
            Assert.Same(handlerError, Assert.Throws<InvalidOperationException>(() => command.ExecuteReader()));
            Assert.True(inner.LastReader!.IsDisposed);
#if !NET35
            Assert.Same(handlerError, await Assert.ThrowsAsync<InvalidOperationException>(() => command.ExecuteReaderAsync(TestContext.Current.CancellationToken)));
            Assert.True(inner.LastReader!.IsDisposed);
#endif
        }

        [Fact]
#if NET35
        public void ReaderHandlerFailureWithCloseConnectionDoesNotReportConnectionLeak()
#else
        public async Task ReaderHandlerFailureWithCloseConnectionDoesNotReportConnectionLeak()
#endif
        {
            int leakCount = 0;
            var handlerError = new InvalidOperationException("handler failure");
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = _ => throw handlerError,
                DisposeLeakDetected = info => { if (info.Kind == DbObjectKind.Connection) leakCount++; },
            };

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#if NET35
            void Execute(CommandBehavior behavior, bool disposeThrows)
#else
            async Task Execute(CommandBehavior behavior, bool disposeThrows, bool asyncExecution)
#endif
            {
                var innerConnection = new TestConnection(true);
#pragma warning disable CA2000
                var connection = new TracingConnection(innerConnection, handler);
#pragma warning restore CA2000
                using var inner = new TestCommand
                {
                    Connection = innerConnection,
                    CommandText = "SELECT 1",
                    ReaderDisposeException = disposeThrows ? new NotSupportedException("dispose failure") : null,
                };
                using var command = new TracingCommand(inner, handler, connection);
#if !NET35
                if (asyncExecution)
                    Assert.Same(handlerError, await Assert.ThrowsAsync<InvalidOperationException>(() => command.ExecuteReaderAsync(behavior, TestContext.Current.CancellationToken)));
                else
#endif
                Assert.Same(handlerError, Assert.Throws<InvalidOperationException>(() => command.ExecuteReader(behavior)));
                Assert.True(inner.LastReader!.IsDisposed);
                Assert.Equal((behavior & CommandBehavior.CloseConnection) != 0 ? ConnectionState.Closed : ConnectionState.Open, innerConnection.State);
            }

#if NET35
            foreach (bool asyncExecution in new[] { false })
#else
            foreach (bool asyncExecution in new[] { false, true })
#endif
            {
                foreach (var behavior in new[] { CommandBehavior.CloseConnection, CommandBehavior.CloseConnection | CommandBehavior.SingleResult, CommandBehavior.Default })
                {
                    foreach (bool disposeThrows in new[] { false, true })
                    {
                        leakCount = 0;
#if NET35
                        Execute(behavior, disposeThrows);
#else
                        await Execute(behavior, disposeThrows, asyncExecution);
#endif
                        GC.Collect(2);
                        GC.WaitForPendingFinalizers();
                        Assert.Equal(!disposeThrows && (behavior & CommandBehavior.CloseConnection) != 0 ? 0 : 1, leakCount);
                    }
                }
            }
        }

        [Fact]
#if NET35
        public void ReaderUsesConnectionFromExecutionWhenConnectionChanges()
#else
        public async Task ReaderUsesConnectionFromExecutionWhenConnectionChanges()
#endif
        {
            var leaks = new List<Guid>();
            var handlerError = new InvalidOperationException("handler failure");

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#if NET35
            Guid Execute(bool handlerThrows)
#else
            async Task<Guid> Execute(bool handlerThrows, bool asyncExecution)
#endif
            {
                var handler = new TestTraceHandler
                {
                    ConnectionOpened = _ => { },
                    ConnectionClosed = _ => { },
                    CommandExecuting = _ => { },
                    DataReaderClosed = _ => { },
                    DisposeLeakDetected = info => { if (info.Kind == DbObjectKind.Connection) leaks.Add(info.Id); },
                };
                using var originalInner = new TestConnection(true);
                using var replacementInner = new TestConnection(true);
#pragma warning disable CA2000
                var original = new TracingConnection(originalInner, handler);
                var replacement = new TracingConnection(replacementInner, handler);
#pragma warning restore CA2000
                using var inner = new TestCommand { Connection = originalInner, CommandText = "SELECT 1" };
                using var command = new TracingCommand(inner, handler, original);
                inner.ExecuteAction = () =>
                {
                    command.Connection = replacement;
                    inner.Connection = originalInner;
                };
                handler.CommandExecuted = _ =>
                {
                    command.Connection = replacement;
                    if (handlerThrows)
                        throw handlerError;
                };

                if (handlerThrows)
                {
#if !NET35
                    if (asyncExecution)
                        Assert.Same(handlerError, await Assert.ThrowsAsync<InvalidOperationException>(() => command.ExecuteReaderAsync(CommandBehavior.CloseConnection, TestContext.Current.CancellationToken)));
                    else
#endif
                    Assert.Same(handlerError, Assert.Throws<InvalidOperationException>(() => command.ExecuteReader(CommandBehavior.CloseConnection)));
                }
                else
                {
#if !NET35
                    using var reader = asyncExecution
                        ? await command.ExecuteReaderAsync(CommandBehavior.CloseConnection, TestContext.Current.CancellationToken)
                        : command.ExecuteReader(CommandBehavior.CloseConnection);
#else
                    using var reader = command.ExecuteReader(CommandBehavior.CloseConnection);
#endif
                    Assert.Same(original, reader.GetPrivateFieldValue<TracingConnection>("_connection"));
                }
                Assert.Equal(ConnectionState.Closed, originalInner.State);
                Assert.Equal(ConnectionState.Open, replacementInner.State);
                return replacement.Info.Id;
            }

#if NET35
            foreach (bool asyncExecution in new[] { false })
#else
            foreach (bool asyncExecution in new[] { false, true })
#endif
            {
                foreach (bool handlerThrows in new[] { false, true })
                {
                    leaks.Clear();
#if NET35
                    var replacementId = Execute(handlerThrows);
#else
                    var replacementId = await Execute(handlerThrows, asyncExecution);
#endif
                    GC.Collect(2);
                    GC.WaitForPendingFinalizers();
                    Assert.Equal(replacementId, Assert.Single(leaks));
                }
            }
        }

        [Fact]
        public void DisposeTest()
        {
            var traceHandler = new TestTraceHandler();
#pragma warning disable CA2000
            var innerCommand = new TestCommand();
#pragma warning restore CA2000
            var tracingCommand = new TracingCommand(innerCommand, traceHandler);
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler);
            Assert.False(innerCommand.IsDisposed);
            tracingCommand.Dispose();
            Assert.True(innerCommand.IsDisposed);
        }

        [Fact]
#if LIBRARY_NET
        public async Task DisposeAsyncTest()
        {
            var traceHandler = new TestTraceHandler();
#pragma warning disable CA2000
            var innerCommand = new TestCommand();
#pragma warning restore CA2000
            var tracingCommand = new TracingCommand(innerCommand, traceHandler);
            await using var cnn = new TestConnection();
            await using var tracingConnection = new TracingConnection(cnn, traceHandler);
            Assert.False(innerCommand.IsDisposed);
            await tracingCommand.DisposeAsync();
            Assert.True(innerCommand.IsDisposed);
        }
#else
        public void DisposeAsyncTest() { }
#endif

        [Fact]
        public void DisposeLeak()
        {
            int leakCount = 0;
            void Test()
            {
                Guid id = default;
                var traceHandler = new TestTraceHandler
                {
                    ConnectionOpened = (_) => { },
                    ConnectionClosed = (_) => { },
                    CommandExecuting = (_) => { },
                    CommandExecuted = (_) => { },
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.Command, info.Kind);
                        Assert.Equal(id, info.Id);
                        Assert.Equal(nameof(TracingCommandTest), info.CreationMethod?.DeclaringType?.Name);
                        Assert.Equal(nameof(DisposeLeak), info.CreationMethod?.Name);
                        leakCount++;
                    },
                };
#pragma warning disable CA2000
                var innerCommand = new TestCommand();
                var tracingCommand = new TracingCommand(innerCommand, traceHandler);
#pragma warning restore CA2000
                id = tracingCommand.GetPrivateFieldValue<CommandInfo>("_info")?.Id ?? default;
                using var cnn = new TestConnection();
                using var tracingConnection = new TracingConnection(cnn, traceHandler);
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                tracingCommand.Connection = tracingConnection;
                tracingCommand.ExecuteNonQuery();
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
            Func<DataAccessTraceHandler, TracingConnection> CreateOpenConnection = (traceHandler) =>
            {
#pragma warning disable CA2000
                var innerConnection = new TestConnection();
#pragma warning restore CA2000
                var tracingConnection = new TracingConnection(innerConnection, traceHandler);
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                return tracingConnection;
            };

            DbObjectKind kind = DbObjectKind.CommandBuilder;
            int unusedCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                UnusedObjectDetected = (info) =>
                {
                    Assert.Equal(kind, info.Kind);
                    Assert.Equal(nameof(TracingCommandTest), info.CreationMethod?.DeclaringType?.Name);
                    Assert.Equal(nameof(Unused), info.CreationMethod?.Name);
                    if (info.Kind == DbObjectKind.Command)
                    {
                        var ci = Assert.IsType<CommandInfo>(info);
                        Assert.Equal("Unused Test", ci.CommandText);
                    }
                    unusedCount++;
                },
            };
            {
                var tracingConnection = CreateOpenConnection(traceHandler);
                var trans = tracingConnection.BeginTransaction();
                var tracingCommand = tracingConnection.CreateCommand();
                tracingCommand.Transaction = trans;

                tracingCommand.ExecuteNonQuery();

                Assert.Equal(0, unusedCount);
                tracingCommand.Dispose();
                Assert.Equal(0, unusedCount);
                trans.Dispose();
                Assert.Equal(0, unusedCount);
                tracingConnection.Dispose();
                Assert.Equal(0, unusedCount);
            }
            {
                var tracingConnection = CreateOpenConnection(traceHandler);
                var trans = tracingConnection.BeginTransaction();
                var tracingCommand = tracingConnection.CreateCommand();
                tracingCommand.Transaction = trans;
                tracingCommand.CommandText = "Unused Test";

                Assert.Equal(0, unusedCount);
                kind = DbObjectKind.Command;
                tracingCommand.Dispose();
                Assert.Equal(1, unusedCount);
                kind = DbObjectKind.Transaction;
                trans.Dispose();
                Assert.Equal(2, unusedCount);
                kind = DbObjectKind.Connection;
                tracingConnection.Dispose();
                Assert.Equal(3, unusedCount);
            }
        }

        [Fact]
#if LIBRARY_NET
        public async Task UnusedAsync()
        {
            static async Task<TracingConnection> CreateOpenConnection(DataAccessTraceHandler traceHandler)
            {
#pragma warning disable CA2000
                var innerConnection = new TestConnection();
#pragma warning restore CA2000
                var tracingConnection = new TracingConnection(innerConnection, traceHandler);
                tracingConnection.ConnectionString = "test";
                await tracingConnection.OpenAsync(TestContext.Current.CancellationToken);
                return tracingConnection;
            }

            DbObjectKind kind = DbObjectKind.CommandBuilder;
            int unusedCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                UnusedObjectDetected = (info) =>
                {
                    Assert.Equal(kind, info.Kind);
                    // トランザクションも、内部の接続の BeginDbTransactionAsync が中断する前に取得した呼び出し元になる。
                    var fullName = info.CreationMethod?.DeclaringType?.FullName;
                    Assert.True(fullName?.Contains(nameof(TracingCommandTest)) ?? false, fullName ?? "(null)");
                    Assert.True(fullName?.Contains(nameof(UnusedAsync)) ?? false, fullName ?? "(null)");
                    unusedCount++;
                },
            };
            {
                var tracingConnection = await CreateOpenConnection(traceHandler);
                var trans = await tracingConnection.BeginTransactionAsync(TestContext.Current.CancellationToken);
                var tracingCommand = tracingConnection.CreateCommand();
                tracingCommand.Transaction = trans;

                await tracingCommand.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

                Assert.Equal(0, unusedCount);
                await tracingCommand.DisposeAsync();
                Assert.Equal(0, unusedCount);
                await trans.DisposeAsync();
                Assert.Equal(0, unusedCount);
                await tracingConnection.DisposeAsync();
                Assert.Equal(0, unusedCount);
            }
            {
                var tracingConnection = await CreateOpenConnection(traceHandler);
                var trans = await tracingConnection.BeginTransactionAsync(TestContext.Current.CancellationToken);
                var tracingCommand = tracingConnection.CreateCommand();
                tracingCommand.Transaction = trans;

                Assert.Equal(0, unusedCount);
                kind = DbObjectKind.Command;
                await tracingCommand.DisposeAsync();
                Assert.Equal(1, unusedCount);
                kind = DbObjectKind.Transaction;
                await trans.DisposeAsync();
                Assert.Equal(2, unusedCount);
                kind = DbObjectKind.Connection;
                await tracingConnection.DisposeAsync();
                Assert.Equal(3, unusedCount);
            }
        }
#else
        public void UnusedAsync() { }
#endif

        [Fact]
        public void UnusedWithLoop()
        {
            static TracingConnection CreateOpenConnection(DataAccessTraceHandler traceHandler)
            {
#pragma warning disable CA2000
                var innerConnection = new TestConnection();
#pragma warning restore CA2000
                var tracingConnection = new TracingConnection(innerConnection, traceHandler);
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                return tracingConnection;
            }

            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                UnusedObjectDetected = (info) =>
                {
                    Assert.Fail();
                },
            };

            var tracingConnection = CreateOpenConnection(traceHandler);
            var trans = tracingConnection.BeginTransaction();

            var insertCommand = CreateCommandForTest(tracingConnection);
            var updateCommand = CreateCommandForTest(tracingConnection);
            var deleteCommand = CreateCommandForTest(tracingConnection);
            insertCommand.Transaction = trans;
            updateCommand.Transaction = trans;
            deleteCommand.Transaction = trans;

            List<int> updateTargetList = [1];
            foreach (var data in updateTargetList)
            {
                switch (data)
                {
                    case 0:
                        insertCommand.ExecuteNonQuery();
                        Assert.Fail();
                        break;
                    case 1:
                        updateCommand.ExecuteNonQuery();
                        break;
                    case 2:
                        deleteCommand.ExecuteNonQuery();
                        Assert.Fail();
                        break;
                }
            }

            insertCommand.Dispose();
            updateCommand.Dispose();
            deleteCommand.Dispose();
            trans.Dispose();
            tracingConnection.Dispose();
        }

        [Fact]
#if LIBRARY_NET
        public async Task UnusedWithLoopAsync()
        {
            static async Task<TracingConnection> CreateOpenConnection(DataAccessTraceHandler traceHandler)
            {
#pragma warning disable CA2000
                var innerConnection = new TestConnection();
#pragma warning restore CA2000
                var tracingConnection = new TracingConnection(innerConnection, traceHandler);
                tracingConnection.ConnectionString = "test";
                await tracingConnection.OpenAsync(TestContext.Current.CancellationToken);
                return tracingConnection;
            }

            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                UnusedObjectDetected = (info) =>
                {
                    Assert.Fail();
                },
            };

            var tracingConnection = await CreateOpenConnection(traceHandler);
            var trans = await tracingConnection.BeginTransactionAsync(TestContext.Current.CancellationToken);

            var insertCommand = CreateCommandForTest(tracingConnection);
            var updateCommand = CreateCommandForTest(tracingConnection);
            var deleteCommand = CreateCommandForTest(tracingConnection);
            insertCommand.Transaction = trans;
            updateCommand.Transaction = trans;
            deleteCommand.Transaction = trans;

            List<int> updateTargetList = [1];
            foreach (var data in updateTargetList)
            {
                switch (data)
                {
                    case 0:
                        await insertCommand.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
                        Assert.Fail();
                        break;
                    case 1:
                        await updateCommand.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
                        break;
                    case 2:
                        await deleteCommand.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
                        Assert.Fail();
                        break;
                }
            }

            await insertCommand.DisposeAsync();
            await updateCommand.DisposeAsync();
            await deleteCommand.DisposeAsync();
            await trans.DisposeAsync();
            await tracingConnection.DisposeAsync();
        }
#else
        public void UnusedWithLoopAsync() { }
#endif

        [Fact]
#if !NET35
        public async Task InvalidParameter()
#else
        public void InvalidParameter()
#endif
        {
            var traceHandler = new DefaultDataAccessTraceHandler();
            using var innerConnection = new TestConnection();
            using var tracingConnection = new TracingConnection(innerConnection, traceHandler);
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, new TracingContext(traceHandler, isParameterValidationEnabled: true), tracingConnection);
            tracingCommand.CommandText = TestCommandText;
            tracingCommand.CommandType = CommandType.Text;
            tracingCommand.Parameters.Add(new TestParameter { ParameterName = "@P1", Value = "value1" });
            tracingCommand.Parameters.Add(new TestParameter { ParameterName = "@P2", Value = "value2" });
            tracingCommand.Parameters.Add(new TestParameter { ParameterName = "@P3", Value = "value3" });

            static void CheckCommandExecutionInfo(CommandExecutionInfo info)
            {
                Assert.Equal(CommandType.Text, info.CommandType);
                Assert.Equal(TestCommandText, info.CommandText);

                Assert.Equal("SELECT 'value1', 'value2' ", info.GetParameterExpandedCommandText());
                var parameters = info.GetParameters().ToList();
                Assert.Equal(3, parameters.Count);
                Assert.Equal("@P1", parameters[0].ParameterName);
                Assert.Equal("value1", parameters[0].Value);
                Assert.Equal("@P2", parameters[1].ParameterName);
                Assert.Equal("value2", parameters[1].Value);
                Assert.Equal("@P3", parameters[2].ParameterName);
                Assert.Equal("value3", parameters[2].Value);

                Assert.Equal(TimeSpan.Zero, info.Duration);
                Assert.Equal(0, info.RecordsAffected);
                Assert.Null(info.Exception);

                var parameterCollection = info.GetPrivateFieldValue<object>("_parameterCollection");
                Assert.Null(parameterCollection);
            }

            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            tracingCommand.Connection = tracingConnection;
            cmd.ExecuteReaderDataTable = new DataTable();

            var ex = Assert.Throws<InvalidParameterException>(tracingCommand.ExecuteReader);
            var info = ex.ExecutionInfo;
            CheckCommandExecutionInfo(info);

#if !NET35
            ex = await Assert.ThrowsAsync<InvalidParameterException>(async () => await tracingCommand.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
            info = ex.ExecutionInfo;
            CheckCommandExecutionInfo(info);
#endif
        }

        [Fact]
        public void ThrowOnCommandExecuting()
        {
            CommandExecutionInfo? executionInfo = null;
            var exception = new Exception("test");
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (info) =>
                {
                    var parameterCollection = info.GetPrivateFieldValue<object>("_parameterCollection");
                    Assert.NotNull(parameterCollection);
                    executionInfo = info;
                    throw exception;
                },
                CommandExecuted = (info) =>
                {
                    Assert.Fail();
                },
            };
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler);
            using var tracingCommand = CreateCommandForTest(tracingConnection);
            var cmd = (TestCommand)tracingCommand.GetInnerCommand();
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();

            var ex = Assert.Throws<Exception>(() => tracingCommand.ExecuteNonQuery());
            Assert.Equal(exception, ex);
            Assert.NotNull(executionInfo);
            var parameterCollection = executionInfo!.GetPrivateFieldValue<object>("_parameterCollection");
            Assert.Null(parameterCollection);
        }
    }
}
