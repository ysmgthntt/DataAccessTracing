using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingCommandTest
    {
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

        private static void CheckExecutedInfo(CommandExecutionInfo info, Guid id, Guid executionId, Guid connectionId, int delay, int recordsAffected, CommandStopwatches stopwatches)
        {
            Assert.Equal(id, info.CommandInfo.Id);
            Assert.Equal(executionId, info.ExecutionId);
            Assert.Equal(connectionId, info.ConnectionInfo?.ConnectionId);
            stopwatches.CheckStopped(info, delay);
            Assert.Equal(recordsAffected, info.RecordsAffected);
            Assert.Null(info.Exception);
        }

        private sealed class CommandExecution : IDisposable
        {
            private readonly TestConnection _innerConnection = new();
            private int _executingCount;
            private int _executedCount;
            private int _recordsAffected;

            public TracingConnection Connection { get; }
            public TracingCommand Command { get; }
            public TestCommand InnerCommand { get; }

            public CommandExecution(string method, string caller, int delay)
            {
                var stopwatches = new CommandStopwatches();
                Guid connectionId = default, executionId = default;
                var handler = new TestTraceHandler
                {
                    ConnectionOpened = info => connectionId = info.ConnectionId,
                    ConnectionClosed = _ => { },
                };
                if (method is "ExecuteDbDataReader" or "ExecuteDbDataReaderAsync")
                    handler.DataReaderClosed = _ => { };

                Connection = new TracingConnection(_innerConnection, handler, stopwatches.Create);
                Command = CreateCommandForTest(Connection);
                InnerCommand = (TestCommand)Command.GetInnerCommand();
                Guid id = Command.GetPrivateFieldValue<CommandInfo>("_info")?.Id ?? default;
                Connection.ConnectionString = "test";
                InnerCommand.ExecuteAction = () => stopwatches.AdvanceExecution(delay);

                handler.CommandExecuting = info =>
                {
                    stopwatches.CaptureExecution(info);
                    CheckExecutingInfo(info, id, executionId, connectionId, method);
                    if (method.EndsWith("Async", StringComparison.Ordinal))
                    {
                        string? fullName = info.CallerMethod?.DeclaringType?.FullName;
                        Assert.True(fullName?.Contains(nameof(TracingCommandTest)) ?? false);
                        Assert.True(fullName?.Contains(caller) ?? false);
                    }
                    else
                    {
                        Assert.Equal(nameof(TracingCommandTest), info.CallerMethod?.DeclaringType?.Name);
                        Assert.Equal(caller, info.CallerMethod?.Name);
                    }

                    executionId = info.ExecutionId;
                    _executingCount++;
                };
                handler.CommandExecuted = info =>
                {
                    CheckExecutedInfo(info, id, executionId, connectionId, delay, _recordsAffected, stopwatches);
                    _executedCount++;
                };
            }

            public void SetNonQueryResult(int recordsAffected)
            {
                _recordsAffected = recordsAffected;
                InnerCommand.ExecuteNonQueryResult = recordsAffected;
            }

            public void CheckCounts(int expected)
            {
                Assert.Equal(expected, _executingCount);
                Assert.Equal(expected, _executedCount);
            }

            public void Dispose()
            {
                using (_innerConnection)
                using (Connection)
                    Command.Dispose();
            }
        }

        private static void CheckReader(DbDataReader result)
        {
            var reader = Assert.IsType<TracingDataReader>(result);
            Assert.IsType<TestDataReader>(reader.GetPrivateFieldValue<DbDataReader>("_innerReader"));
        }

        [Fact]
        public void ExecuteNonQueryTest()
        {
            using var execution = new CommandExecution("ExecuteNonQuery", nameof(ExecuteNonQueryTest), 500);
            execution.Connection.Open();
            execution.CheckCounts(0);
            for (int i = 1; i <= 3; i++)
            {
                int expected = 42 * i;
                execution.SetNonQueryResult(expected);
                int result = execution.Command.ExecuteNonQuery();
                execution.CheckCounts(i);
                Assert.Equal(expected, result);
            }
        }

        [Fact]
#if !NET35
        public async Task ExecuteNonQueryAsyncTest()
        {
            using var execution = new CommandExecution("ExecuteNonQueryAsync", nameof(ExecuteNonQueryAsyncTest), 600);
            await execution.Connection.OpenAsync(TestContext.Current.CancellationToken);
            execution.CheckCounts(0);
            for (int i = 1; i <= 3; i++)
            {
                int expected = 42 * i;
                execution.SetNonQueryResult(expected);
                int result = await execution.Command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
                execution.CheckCounts(i);
                Assert.Equal(expected, result);
            }
        }
#else
        public void ExecuteNonQueryAsyncTest() { }
#endif

        [Fact]
        public void ExecuteScalarTest()
        {
            using var execution = new CommandExecution("ExecuteScalar", nameof(ExecuteScalarTest), 700);
            execution.Connection.Open();
            execution.CheckCounts(0);
            for (int i = 1; i <= 3; i++)
            {
                var expected = new object();
                execution.InnerCommand.ExecuteScalarResult = expected;
                object? result = execution.Command.ExecuteScalar();
                execution.CheckCounts(i);
                Assert.Equal(expected, result);
            }
        }

        [Fact]
#if !NET35
        public async Task ExecuteScalarAsyncTest()
        {
            using var execution = new CommandExecution("ExecuteScalarAsync", nameof(ExecuteScalarAsyncTest), 800);
            await execution.Connection.OpenAsync(TestContext.Current.CancellationToken);
            execution.CheckCounts(0);
            for (int i = 1; i <= 3; i++)
            {
                var expected = new object();
                execution.InnerCommand.ExecuteScalarResult = expected;
                object? result = await execution.Command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
                execution.CheckCounts(i);
                Assert.Equal(expected, result);
            }
        }
#else
        public void ExecuteScalarAsyncTest() { }
#endif

        [Fact]
        public void ExecuteReaderTest()
        {
            using var execution = new CommandExecution("ExecuteDbDataReader", nameof(ExecuteReaderTest), 900);
            execution.Connection.Open();
            execution.CheckCounts(0);
            for (int i = 1; i <= 3; i++)
            {
                using DbDataReader result = execution.Command.ExecuteReader();
                execution.CheckCounts(i);
                CheckReader(result);
            }
        }

        [Fact]
#if !NET35
        public async Task ExecuteReaderAsyncTest()
        {
            using var execution = new CommandExecution("ExecuteDbDataReaderAsync", nameof(ExecuteReaderAsyncTest), 1000);
            await execution.Connection.OpenAsync(TestContext.Current.CancellationToken);
            execution.CheckCounts(0);
            for (int i = 1; i <= 3; i++)
            {
                using DbDataReader result = await execution.Command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
                execution.CheckCounts(i);
                CheckReader(result);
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
    }
}
