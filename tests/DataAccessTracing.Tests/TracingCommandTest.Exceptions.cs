using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingCommandTest
    {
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
