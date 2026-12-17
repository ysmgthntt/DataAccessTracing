using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingCommandTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
    {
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
    }
}
