using System.Data;
using System.Diagnostics;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class DefaultDataAccessTraceHandlerTest
    {
        // Trace はプロセス全体で共有され、並行するテストも書き込むため、すべてのメッセージを集めて ID で絞り込む。
        private sealed class CollectingTraceListener : TraceListener
        {
            private readonly List<string> _messages = [];

            public string[] GetMessages(Guid id)
            {
                lock (_messages)
                    return _messages.Where(m => m.Contains(id.ToString())).ToArray();
            }

            public override void Write(string? message) => WriteLine(message);

            public override void WriteLine(string? message)
            {
                lock (_messages)
                    _messages.Add(message ?? "");
            }
        }

        private static string[] CaptureMessages(Guid id, Action action)
        {
            var listener = new CollectingTraceListener();
            Trace.Listeners.Add(listener);
            try
            {
                action();
            }
            finally
            {
                Trace.Listeners.Remove(listener);
            }
            return listener.GetMessages(id);
        }

        private static CommandExecutionInfo CreateExecutionInfo(TracingContext context, string commandText, Guid? batchExecutionId = null)
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@a", Value = 1, DbType = DbType.Int32 },
            ];
            return new CommandExecutionInfo(new CommandInfo(context), null, null, commandText, CommandType.Text, parameters,
                "ExecuteNonQuery", null, context, SystemStopwatch.Factory(), batchExecutionId);
        }

        [Fact]
        public void OnCommandExceptionWritesNothingByDefault()
        {
            var handler = new DefaultDataAccessTraceHandler();
            Assert.False(handler.IsCommandExceptionTraceEnabled);

            var info = CreateExecutionInfo(new TracingContext(handler), "SELECT A, B FROM T WHERE A = @a");
            Assert.Empty(CaptureMessages(info.ExecutionId, () => handler.NotifyCommandException(info, new InvalidOperationException("test error"))));
        }

        [Fact]
        public void OnCommandExceptionWritesFormattedCommandTextWhenEnabled()
        {
            var handler = new DefaultDataAccessTraceHandler { IsCommandExceptionTraceEnabled = true };
            var info = CreateExecutionInfo(new TracingContext(handler), "SELECT A, B FROM T WHERE A = @a");
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => handler.NotifyCommandException(info, new InvalidOperationException("test error"))));

            var nl = Environment.NewLine;
            Assert.Equal($"Command Exception: ExecuteNonQuery, System.InvalidOperationException: test error{nl}"
                + $"SELECT A{nl}     , B{nl}  FROM T{nl} WHERE A = 1{nl}Execution Id: {info.ExecutionId}", message);
        }

#if NET
        private sealed class CommandExceptionRecordingHandler : DefaultDataAccessTraceHandler
        {
            public List<CommandExecutionInfo> CommandExceptions { get; } = [];

            protected override void OnCommandException(CommandExecutionInfo info)
            {
                CommandExceptions.Add(info);
                base.OnCommandException(info);
            }
        }

        private static BatchExecutionInfo CreateBatchExecutionInfo(TracingContext context)
        {
            var batchExecutionId = Guid.NewGuid();
            CommandExecutionInfo[] commandExecutions =
            [
                CreateExecutionInfo(context, "SELECT A FROM T WHERE A = @a", batchExecutionId),
                CreateExecutionInfo(context, "UPDATE T SET A = @a, B = 2", batchExecutionId),
            ];
            return new BatchExecutionInfo(batchExecutionId, new CommandInfo(context), null, null, "ExecuteNonQuery", null,
                commandExecutions, context, SystemStopwatch.Factory());
        }

        [Fact]
        public void OnBatchExceptionWritesNothingByDefault()
        {
            var handler = new CommandExceptionRecordingHandler();
            var info = CreateBatchExecutionInfo(new TracingContext(handler));

            Assert.Empty(CaptureMessages(info.BatchExecutionId, () => handler.NotifyBatchException(info, new InvalidOperationException("test error"))));
            Assert.Same(info.CommandExecutions[0], Assert.Single(handler.CommandExceptions));
        }

        [Fact]
        public void OnBatchExceptionWritesAllFormattedCommandTextsWhenEnabled()
        {
            var handler = new CommandExceptionRecordingHandler { IsCommandExceptionTraceEnabled = true };
            var info = CreateBatchExecutionInfo(new TracingContext(handler));
            var message = Assert.Single(CaptureMessages(info.BatchExecutionId, () => handler.NotifyBatchException(info, new InvalidOperationException("test error"))));

            // 失敗したコマンドは特定できないため、先頭のコマンドだけを Command Exception として出力せず、すべてのコマンドを出力する。
            var nl = Environment.NewLine;
            Assert.Equal($"Batch Exception: ExecuteNonQuery, System.InvalidOperationException: test error{nl}"
                + $"SELECT A{nl}  FROM T{nl} WHERE A = 1{nl}Execution Id: {info.CommandExecutions[0].ExecutionId}{nl}"
                + $"UPDATE T{nl}   SET A = 1{nl}     , B = 2{nl}Execution Id: {info.CommandExecutions[1].ExecutionId}{nl}"
                + $"Batch Id: {info.BatchExecutionId}", message);
            // 継承先の OnCommandException は、これまでどおり先頭のコマンドで呼ばれる。
            Assert.Same(info.CommandExecutions[0], Assert.Single(handler.CommandExceptions));
        }
#endif
    }
}
