using System.Data;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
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

        private static CommandExecutionInfo CreateExecutionInfo(TracingContext context, string commandText, Guid? batchExecutionId = null, MethodBase? callerMethod = null,
            IStopwatch? stopwatch = null)
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@a", Value = 1, DbType = DbType.Int32 },
            ];
            return new CommandExecutionInfo(new CommandInfo(context), null, null, commandText, CommandType.Text, parameters,
                "ExecuteNonQuery", callerMethod, context, stopwatch ?? SystemStopwatch.Factory(), batchExecutionId);
        }

        [Fact]
        public void OnConnectionClosedWritesDuration()
        {
            var handler = new DefaultDataAccessTraceHandler();
            var stopwatch = new TestStopwatch();
            var info = new ConnectionInfo(new TracingContext(handler), stopwatch);
            var connectionId = info.Open(null);
            info.Start();
            stopwatch.Advance(TimeSpan.FromSeconds(3));
            info.Close();

            var message = Assert.Single(CaptureMessages(connectionId, () => handler.OnConnectionClosed(info)));
            Assert.Equal($"Connection Closed Id: {connectionId}, Duration: {TimeSpan.FromSeconds(3)}", message);
        }

        [Fact]
        public void TransactionEventsWriteConnectionIdAndDuration()
        {
            var handler = new DefaultDataAccessTraceHandler();
            var context = new TracingContext(handler);
            var connection = new ConnectionInfo(context, new TestStopwatch());
            var connectionId = connection.Open(null);
            var stopwatch = new TestStopwatch();
            var info = new TransactionInfo(null, connection, IsolationLevel.ReadCommitted, stopwatch);
            info.Begin();
            stopwatch.Advance(TimeSpan.FromSeconds(2));
            info.End();

            var messages = CaptureMessages(info.Id, () =>
            {
                handler.OnBeginTransaction(info);
                handler.OnCommitTransaction(info);
                handler.OnRollbackTransaction(info);
            });
            var duration = TimeSpan.FromSeconds(2);
            Assert.Equal(new[]
            {
                $"Begin Transaction Id: {info.Id}, Connection Id: {connectionId}",
                $"Commit Transaction Id: {info.Id}, Connection Id: {connectionId}, Duration: {duration}",
                $"Rollback Transaction Id: {info.Id}, Connection Id: {connectionId}, Duration: {duration}",
            }, messages);
        }

        [Fact]
        public void OnCommandExecutedAndOnDataReaderClosedWriteResults()
        {
            var handler = new DefaultDataAccessTraceHandler();
            var batchExecutionId = Guid.NewGuid();
            var stopwatch = new TestStopwatch();
            var info = CreateExecutionInfo(new TracingContext(handler), "UPDATE T SET A = @a", batchExecutionId, stopwatch: stopwatch);
            info.Begin();
            stopwatch.Advance(TimeSpan.FromSeconds(1));
            info.RecordsAffected = 3;
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => handler.NotifyCommandExecuted(info)));
            Assert.Equal($"Command Executed: ExecuteNonQuery, Duration: {TimeSpan.FromSeconds(1)}, RecordsAffected: 3, Execution Id: {info.ExecutionId}, Batch Id: {batchExecutionId}", message);

            var reader = new DataReaderInfo(null, info.ExecutionId, batchExecutionId, new TestStopwatch());
            reader.Close(5);
            message = Assert.Single(CaptureMessages(info.ExecutionId, () => handler.OnDataReaderClosed(reader)));
            Assert.Equal($"RowCount: 5, Execution Id: {info.ExecutionId}, Batch Id: {batchExecutionId}", message);
        }

        [Fact]
        public void DetectionEventsWriteDetails()
        {
            var handler = new DefaultDataAccessTraceHandler();
            var method = typeof(DefaultDataAccessTraceHandlerTest).GetMethod(nameof(DetectionEventsWriteDetails))!;
            var methodName = $"{typeof(DefaultDataAccessTraceHandlerTest).FullName}.{nameof(DetectionEventsWriteDetails)}";
            // 接続の作成元のメソッドが空になるよう、呼び出し元の取得を無効にする。
            var context = new TracingContext(handler, isCallerMethodCaptureEnabled: false);
            var connectionStopwatch = new TestStopwatch();
            var connection = new ConnectionInfo(context, connectionStopwatch);
            var connectionId = connection.Open(method);
            connection.Start();
            connectionStopwatch.Advance(TimeSpan.FromSeconds(4));

            var message = Assert.Single(CaptureMessages(connectionId, () => handler.OnLongOpenConnectionDetected(connection)));
            Assert.Equal($"Long open connection detected Id: {connectionId}, Duration: {TimeSpan.FromSeconds(4)}, Open Method: {methodName}, Creation Method: ", message);
            message = Assert.Single(CaptureMessages(connectionId, () => handler.OnTooManyOpenConnectionsDetected(connection, 7)));
            Assert.Equal($"Too many open connections detected Count: 7, Id: {connectionId}, Open Method: {methodName}, Creation Method: ", message);

            var transactionStopwatch = new TestStopwatch();
            var transaction = new TransactionInfo(method, connection, IsolationLevel.ReadCommitted, transactionStopwatch);
            transaction.Begin();
            transactionStopwatch.Advance(TimeSpan.FromSeconds(5));
            message = Assert.Single(CaptureMessages(transaction.Id, () => handler.OnLongRunningTransactionDetected(transaction)));
            Assert.Equal($"Long running transaction detected Id: {transaction.Id}, Connection Id: {connectionId}, Duration: {TimeSpan.FromSeconds(5)}, Creation Method: {methodName}", message);

            var reader = new DataReaderInfo(method, Guid.NewGuid(), null, new TestStopwatch());
            message = Assert.Single(CaptureMessages(reader.Id, () => DataAccessTraceHandler.NotifyDisposeLeak(handler, reader)));
            Assert.Equal($"Dispose leak detected DataReader Id: {reader.Id}, Creation Method: {methodName}", message);

            var diagnosticId = Guid.NewGuid();
            message = Assert.Single(CaptureMessages(diagnosticId, () => handler.OnDiagnosticMessage($"diagnostic {diagnosticId}")));
            Assert.Equal($"diagnostic {diagnosticId}", message);
        }

        [Fact]
        public void OnConnectionOpenedWritesOpenMethodWhenKnown()
        {
            var handler = new DefaultDataAccessTraceHandler();
            var info = new ConnectionInfo(new TracingContext(handler), SystemStopwatch.Factory());

            var openMethod = typeof(DefaultDataAccessTraceHandlerTest).GetMethod(nameof(OnConnectionOpenedWritesOpenMethodWhenKnown))!;
            var connectionId = info.Open(openMethod);
            var message = Assert.Single(CaptureMessages(connectionId, () => handler.OnConnectionOpened(info)));
            Assert.Equal($"Connection Opened Id: {connectionId}, Open Method: {typeof(DefaultDataAccessTraceHandlerTest).FullName}.{nameof(OnConnectionOpenedWritesOpenMethodWhenKnown)}", message);

            connectionId = info.Open(null);
            message = Assert.Single(CaptureMessages(connectionId, () => handler.OnConnectionOpened(info)));
            Assert.Equal($"Connection Opened Id: {connectionId}", message);
        }

        [Fact]
        public void OnCommandExecutingWritesExpandedCommandTextAndCaller()
        {
            var handler = new DefaultDataAccessTraceHandler();
            var callerMethod = typeof(DefaultDataAccessTraceHandlerTest).GetMethod(nameof(OnCommandExecutingWritesExpandedCommandTextAndCaller))!;
            var info = CreateExecutionInfo(new TracingContext(handler), "SELECT A FROM T WHERE A = @a", callerMethod: callerMethod);
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => handler.NotifyCommandExecuting(info)));

            var nl = Environment.NewLine;
            Assert.Equal($"[ExecuteNonQuery]{nl}SELECT A FROM T WHERE A = 1{nl}"
                + $"Caller: {typeof(DefaultDataAccessTraceHandlerTest).FullName}.{nameof(OnCommandExecutingWritesExpandedCommandTextAndCaller)}, Execution Id: {info.ExecutionId}", message);
        }

        [Fact]
        public void OnCommandExecutingOmitsUnknownCallerAndWritesBatchId()
        {
            var handler = new DefaultDataAccessTraceHandler();
            var batchExecutionId = Guid.NewGuid();
            var info = CreateExecutionInfo(new TracingContext(handler), "SELECT A FROM T WHERE A = @a", batchExecutionId);
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => handler.NotifyCommandExecuting(info)));

            var nl = Environment.NewLine;
            Assert.Equal($"[ExecuteNonQuery]{nl}SELECT A FROM T WHERE A = 1{nl}Execution Id: {info.ExecutionId}, Batch Id: {batchExecutionId}", message);
        }

        [Fact]
        public void CallerWithoutDeclaringTypeIsWrittenByName()
        {
            var handler = new DefaultDataAccessTraceHandler();
            // DynamicMethod は DeclaringType が null になる。
            var callerMethod = new DynamicMethod("DynamicCaller", typeof(void), Type.EmptyTypes);
            Assert.Null(callerMethod.DeclaringType);
            var info = CreateExecutionInfo(new TracingContext(handler), "SELECT 1", callerMethod: callerMethod);
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => handler.NotifyCommandExecuting(info)));

            var nl = Environment.NewLine;
            Assert.Equal($"[ExecuteNonQuery]{nl}SELECT 1{nl}Caller: DynamicCaller, Execution Id: {info.ExecutionId}", message);
        }

        [Fact]
        public void OnUnusedObjectDetectedWritesCommandText()
        {
            var handler = new DefaultDataAccessTraceHandler();
            var info = new CommandInfo(new TracingContext(handler));

            // CommandText の行も ID で絞り込めるよう、 CommandText に ID を含める。
            info.CommandText = $"SELECT '{info.Id}'";
            var messages = CaptureMessages(info.Id, () => handler.OnUnusedObjectDetected(info));
            Assert.Equal(2, messages.Length);
            Assert.StartsWith($"Unused object detected Command Id: {info.Id}, Creation Method: ", messages[0]);
            Assert.Equal($"CommandText: SELECT '{info.Id}'", messages[1]);
        }

        [Fact]
        public void OnUnusedObjectDetectedWritesCreationMethod()
        {
            var handler = new DefaultDataAccessTraceHandler();
            var creationMethod = typeof(DefaultDataAccessTraceHandlerTest).GetMethod(nameof(OnUnusedObjectDetectedWritesCreationMethod))!;
            var info = new DataReaderInfo(creationMethod, Guid.NewGuid(), null, SystemStopwatch.Factory());
            var message = Assert.Single(CaptureMessages(info.Id, () => handler.OnUnusedObjectDetected(info)));
            Assert.Equal($"Unused object detected DataReader Id: {info.Id}, Creation Method: {typeof(DefaultDataAccessTraceHandlerTest).FullName}.{nameof(OnUnusedObjectDetectedWritesCreationMethod)}", message);

            info = new DataReaderInfo(null, Guid.NewGuid(), null, SystemStopwatch.Factory());
            message = Assert.Single(CaptureMessages(info.Id, () => handler.OnUnusedObjectDetected(info)));
            Assert.Equal($"Unused object detected DataReader Id: {info.Id}, Creation Method: ", message);
        }

        [Fact]
        public void OnCommandExceptionWritesNothingByDefault()
        {
            var handler = new DefaultDataAccessTraceHandler();
            Assert.False(handler.TraceCommandExceptions);

            var info = CreateExecutionInfo(new TracingContext(handler), "SELECT A, B FROM T WHERE A = @a");
            Assert.Empty(CaptureMessages(info.ExecutionId, () => handler.NotifyCommandException(info, new InvalidOperationException("test error"))));
        }

        [Fact]
        public void OnCommandExceptionWritesFormattedCommandTextWhenEnabled()
        {
            var handler = new DefaultDataAccessTraceHandler { TraceCommandExceptions = true };
            var info = CreateExecutionInfo(new TracingContext(handler), "SELECT A, B FROM T WHERE A = @a");
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => handler.NotifyCommandException(info, new InvalidOperationException("test error"))));

            var nl = Environment.NewLine;
            Assert.Equal($"Command Exception: ExecuteNonQuery, System.InvalidOperationException: test error{nl}"
                + $"SELECT A{nl}     , B{nl}  FROM T{nl} WHERE A = 1{nl}Execution Id: {info.ExecutionId}", message);
        }

        [Fact]
        public void OnInvalidParameterDetectedWritesTraceAndThrowsByDefault()
        {
            var handler = new DefaultDataAccessTraceHandler();
            Assert.True(handler.ThrowOnValidationFailure);

            var info = CreateExecutionInfo(new TracingContext(handler, isParameterValidationEnabled: true), "SELECT 1");
            InvalidParameterException? exception = null;
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () =>
            {
                exception = Assert.Throws<InvalidParameterException>(() => info.Begin());
            }));

            Assert.NotNull(exception);
            var nl = Environment.NewLine;
            Assert.Equal($"Invalid parameter detected: MissingInCommandText, CommandText hash: {info.CommandTextHash}, Execution Id: {info.ExecutionId}{nl}"
                + $"Parameters are not referenced in the command text: @a (CommandText hash: {info.CommandTextHash})", message);
        }

        [Fact]
        public void OnInvalidParameterDetectedWritesTraceWithoutThrowingWhenDisabled()
        {
            var handler = new DefaultDataAccessTraceHandler { ThrowOnValidationFailure = false };
            var batchExecutionId = Guid.NewGuid();
            var info = CreateExecutionInfo(new TracingContext(handler, isParameterValidationEnabled: true), "SELECT 1", batchExecutionId);
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => info.Begin()));

            var nl = Environment.NewLine;
            Assert.Equal($"Invalid parameter detected: MissingInCommandText, CommandText hash: {info.CommandTextHash}, Execution Id: {info.ExecutionId}, Batch Id: {batchExecutionId}{nl}"
                + $"Parameters are not referenced in the command text: @a (CommandText hash: {info.CommandTextHash})", message);
        }

        [Fact]
        public void OnCommandTextIssueDetectedWritesTraceAndThrowsByDefault()
        {
            var handler = new DefaultDataAccessTraceHandler();
            Assert.True(handler.ThrowOnValidationFailure);
            Assert.True(handler.ThrowOnCommandTextIssue);

            var info = CreateExecutionInfo(new TracingContext(handler, isCommandTextValidationEnabled: true), "DELETE FROM T");
            CommandTextIssueException? exception = null;
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () =>
            {
                exception = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            }));

            Assert.NotNull(exception);
            var nl = Environment.NewLine;
            Assert.Equal($"Command text issue detected: MissingWhereClause, CommandText hash: {info.CommandTextHash}, Execution Id: {info.ExecutionId}{nl}"
                + $"An UPDATE or DELETE statement has no WHERE clause. (CommandText hash: {info.CommandTextHash})", message);
        }

        [Fact]
        public void OnCommandTextIssueDetectedWritesTraceWithoutThrowingWhenDisabled()
        {
            var handler = new DefaultDataAccessTraceHandler { ThrowOnValidationFailure = false };
            var batchExecutionId = Guid.NewGuid();
            var info = CreateExecutionInfo(new TracingContext(handler, isCommandTextValidationEnabled: true), "DELETE FROM T", batchExecutionId);
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => info.Begin()));

            var nl = Environment.NewLine;
            Assert.Equal($"Command text issue detected: MissingWhereClause, CommandText hash: {info.CommandTextHash}, Execution Id: {info.ExecutionId}, Batch Id: {batchExecutionId}{nl}"
                + $"An UPDATE or DELETE statement has no WHERE clause. (CommandText hash: {info.CommandTextHash})", message);
        }

        [Fact]
        public void OnCommandTextIssueDetectedWritesTraceWithoutThrowingWhenCommandTextIssueThrowDisabled()
        {
            var handler = new DefaultDataAccessTraceHandler { ThrowOnCommandTextIssue = false };
            var info = CreateExecutionInfo(new TracingContext(handler, isCommandTextValidationEnabled: true), "DELETE FROM T");
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => info.Begin()));

            Assert.StartsWith("Command text issue detected: MissingWhereClause, ", message);
        }

        [Fact]
        public void OnInvalidParameterDetectedThrowsWhenCommandTextIssueThrowDisabled()
        {
            // コマンドテキスト検証だけを警告にしても、パラメーター検証は例外のままにする。
            var handler = new DefaultDataAccessTraceHandler { ThrowOnCommandTextIssue = false };
            var info = CreateExecutionInfo(new TracingContext(handler, isParameterValidationEnabled: true), "SELECT 1");

            Assert.Single(CaptureMessages(info.ExecutionId, () => Assert.Throws<InvalidParameterException>(() => info.Begin())));
        }

        [Fact]
        public void ValidationWritesBothParameterAndCommandTextTracesWithoutThrowingWhenDisabled()
        {
            var handler = new DefaultDataAccessTraceHandler { ThrowOnValidationFailure = false };
            var context = new TracingContext(handler, isParameterValidationEnabled: true, isCommandTextValidationEnabled: true);
            var info = CreateExecutionInfo(context, "DELETE FROM T");
            var messages = CaptureMessages(info.ExecutionId, () => info.Begin());

            var nl = Environment.NewLine;
            Assert.Equal(new[]
            {
                $"Invalid parameter detected: MissingInCommandText, CommandText hash: {info.CommandTextHash}, Execution Id: {info.ExecutionId}{nl}"
                    + $"Parameters are not referenced in the command text: @a (CommandText hash: {info.CommandTextHash})",
                $"Command text issue detected: MissingWhereClause, CommandText hash: {info.CommandTextHash}, Execution Id: {info.ExecutionId}{nl}"
                    + $"An UPDATE or DELETE statement has no WHERE clause. (CommandText hash: {info.CommandTextHash})",
            }, messages);
        }

        [Fact]
        public void OnRepeatedQueryDetectedWritesScopeAndCaller()
        {
            var handler = new DefaultDataAccessTraceHandler();
            var callerMethod = typeof(DefaultDataAccessTraceHandlerTest).GetMethod(nameof(OnRepeatedQueryDetectedWritesScopeAndCaller))!;
            var info = CreateExecutionInfo(new TracingContext(handler), "SELECT A FROM T WHERE A = @a", callerMethod: callerMethod);
            using var scope = DataAccessTraceScope.Create("Request");
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => handler.OnRepeatedQueryDetected(new RepeatedQueryDetails(info, info.CommandText, 5, 2, scope))));

            var nl = Environment.NewLine;
            Assert.Equal($"Repeated query detected Count: 5, Distinct Value Sets: 2, Scope: Request ({scope.Id}), Execution Id: {info.ExecutionId}, "
                + $"Caller: {typeof(DefaultDataAccessTraceHandlerTest).FullName}.{nameof(OnRepeatedQueryDetectedWritesScopeAndCaller)}{nl}"
                + "SELECT A FROM T WHERE A = @a", message);
        }

        [Fact]
        public void OnRepeatedQueryDetectedWritesConnectionIdWithoutScope()
        {
            var handler = new DefaultDataAccessTraceHandler();
            var context = new TracingContext(handler);
            var connection = new ConnectionInfo(context, new TestStopwatch());
            var connectionId = connection.Open(null);
            var info = new CommandExecutionInfo(new CommandInfo(context), connection, null, "SELECT 1", CommandType.Text, new TestParameterCollection(),
                "ExecuteScalar", null, context, new TestStopwatch());
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => handler.OnRepeatedQueryDetected(new RepeatedQueryDetails(info, info.CommandText, 3, 1, null))));

            var nl = Environment.NewLine;
            Assert.Equal($"Repeated query detected Count: 3, Distinct Value Sets: 1, Connection Id: {connectionId}, Execution Id: {info.ExecutionId}{nl}SELECT 1", message);
        }

        [Fact]
        public void OnRepeatedQueryDetectedWritesIdOfUnnamedScope()
        {
            var handler = new DefaultDataAccessTraceHandler();
            var info = CreateExecutionInfo(new TracingContext(handler), "SELECT 1");
            using var scope = DataAccessTraceScope.Create();
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => handler.OnRepeatedQueryDetected(new RepeatedQueryDetails(info, info.CommandText, 2, 2, scope))));

            var nl = Environment.NewLine;
            Assert.Equal($"Repeated query detected Count: 2, Distinct Value Sets: 2, Scope: {scope.Id}, Execution Id: {info.ExecutionId}{nl}SELECT 1", message);
        }

        [Fact]
        public void OnUnparameterizedQueryDetectedWritesTraceWithoutThrowing()
        {
            // 検証の例外が有効でも、リテラル違いの検出では例外にしない。
            var handler = new DefaultDataAccessTraceHandler { ThrowOnValidationFailure = true };
            var context = new TracingContext(handler, literalVariationTracker: new());
            var connection = new ConnectionInfo(context, new TestStopwatch());
            var connectionId = connection.Open(null);
            var callerMethod = typeof(DefaultDataAccessTraceHandlerTest).GetMethod(nameof(OnUnparameterizedQueryDetectedWritesTraceWithoutThrowing))!;
            CommandExecutionInfo CreateInfo(string commandText)
                => new(new CommandInfo(context), connection, null, commandText, CommandType.Text, new TestParameterCollection(),
                    "ExecuteScalar", callerMethod, context, new TestStopwatch());

            var first = CreateInfo("SELECT A FROM T WHERE Id = 1");
            Assert.Empty(CaptureMessages(first.ExecutionId, () => first.Begin()));
            var info = CreateInfo("SELECT A FROM T WHERE Id = 2");
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => info.Begin()));

            var nl = Environment.NewLine;
            Assert.Equal($"Unparameterized query detected, Connection Id: {connectionId}, Execution Id: {info.ExecutionId}, "
                + $"Caller: {typeof(DefaultDataAccessTraceHandlerTest).FullName}.{nameof(OnUnparameterizedQueryDetectedWritesTraceWithoutThrowing)}{nl}"
                + "SELECT A FROM T WHERE Id = 2", message);
        }

        [Fact]
        public void OnUnparameterizedQueryDetectedWritesBatchId()
        {
            var handler = new DefaultDataAccessTraceHandler();
            var batchExecutionId = Guid.NewGuid();
            var info = CreateExecutionInfo(new TracingContext(handler), "SELECT 1", batchExecutionId);
            var message = Assert.Single(CaptureMessages(info.ExecutionId, () => handler.OnUnparameterizedQueryDetected(new UnparameterizedQueryDetails(info, "SELECT ?"))));

            var nl = Environment.NewLine;
            Assert.Equal($"Unparameterized query detected, Execution Id: {info.ExecutionId}, Batch Id: {batchExecutionId}{nl}SELECT 1", message);
        }

#if LIBRARY_NET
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
            var handler = new CommandExceptionRecordingHandler { TraceCommandExceptions = true };
            var info = CreateBatchExecutionInfo(new TracingContext(handler));
            // Command Exception の出力にはバッチ ID が含まれないため、先頭のコマンドの ID で絞り込み、
            // OnCommandException で先頭のコマンドが重複して出力されないことも確認する。
            var message = Assert.Single(CaptureMessages(info.CommandExecutions[0].ExecutionId, () => handler.NotifyBatchException(info, new InvalidOperationException("test error"))));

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
