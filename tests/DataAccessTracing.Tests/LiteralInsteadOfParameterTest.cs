using System.Data;
using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class LiteralInsteadOfParameterTest
    {
        private static TracingContext CreateContext(List<CommandExecutionInfo> detected, LiteralVariationTracker? tracker = null)
            => new(new TestTraceHandler { LiteralInsteadOfParameterDetected = details => detected.Add(details.ExecutionInfo) },
                literalVariationTracker: tracker ?? new());

        private static CommandExecutionInfo CreateInfo(TracingContext context, string commandText, CommandType commandType = CommandType.Text, MethodBase? callerMethod = null)
            => new(new CommandInfo(context), null, null, commandText, commandType, new TestParameterCollection(),
                "ExecuteNonQuery", callerMethod, context, SystemStopwatch.Factory());

        private static void Execute(TracingContext context, string commandText, CommandType commandType = CommandType.Text)
            => CreateInfo(context, commandText, commandType).Begin();

        [Fact]
        public void SameLiteralValuesAreNotReported()
        {
            var detected = new List<CommandExecutionInfo>();
            var context = CreateContext(detected);

            Execute(context, "SELECT A FROM T WHERE Status = 'A' AND Id = 1");
            Execute(context, "SELECT A FROM T WHERE Status = 'A' AND Id = 1");
            Execute(context, "SELECT A FROM T WHERE Status = 'A' AND Id = 1");

            Assert.Empty(detected);
        }

        [Fact]
        public void DifferentLiteralValuesAreReportedOncePerShape()
        {
            var detected = new List<CommandExecutionInfo>();
            var context = CreateContext(detected);

            Execute(context, "SELECT A FROM T WHERE Id = 1");
            Assert.Empty(detected);

            var info = CreateInfo(context, "SELECT A FROM T WHERE Id = 2");
            info.Begin();
            Assert.Same(info, Assert.Single(detected));

            // 同じ形は 1 回だけ通知する。
            Execute(context, "SELECT A FROM T WHERE Id = 3");
            Execute(context, "SELECT A FROM T WHERE Id = 1");
            Assert.Single(detected);
        }

        [Fact]
        public void DetailsHaveCommandShapeWithoutLiterals()
        {
            var detected = new List<LiteralInsteadOfParameterDetails>();
            var context = new TracingContext(new TestTraceHandler { LiteralInsteadOfParameterDetected = detected.Add },
                literalVariationTracker: new());

            Execute(context, "SELECT A FROM T WHERE Name = 'a' AND B IN (1, 2)");
            var info = CreateInfo(context, "SELECT A FROM T WHERE Name = 'b' AND B IN (1, 2, 3)");
            info.Begin();

            var details = Assert.Single(detected);
            Assert.Same(info, details.ExecutionInfo);
            Assert.Equal("SELECT A FROM T WHERE Name = ? AND B IN (?)", details.CommandShape);
        }

        [Fact]
        public void DifferentShapesAreTrackedIndependently()
        {
            var detected = new List<CommandExecutionInfo>();
            var context = CreateContext(detected);

            Execute(context, "SELECT A FROM T WHERE Id = 1");
            Execute(context, "SELECT B FROM T WHERE Id = 2");
            Execute(context, "SELECT A FROM T WHERE Name = 'x'");
            Assert.Empty(detected);

            Execute(context, "SELECT B FROM T WHERE Id = 3");
            Assert.Single(detected);
            Execute(context, "SELECT A FROM T WHERE Name = 'y'");
            Assert.Equal(2, detected.Count);
        }

        [Fact]
        public void CommandsWithoutLiteralsAreNotReported()
        {
            var detected = new List<CommandExecutionInfo>();
            var tracker = new LiteralVariationTracker();
            var context = CreateContext(detected, tracker);

            Execute(context, "SELECT A FROM T");
            Execute(context, "SELECT A FROM T WHERE Id = @Id");
            Execute(context, "SELECT A FROM T WHERE Id = @Id");
            Execute(context, "SELECT A FROM T WHERE Id IN (@Ids1, @Ids2)");
            Execute(context, "SELECT A FROM T WHERE Id IN (@Ids1)");
            Assert.Empty(detected);

            // 形にリテラルがないコマンドは覚えない (覚えていれば、リテラルの個数が違うため true になる)。
            Assert.False(tracker.TryReport("SELECT A FROM T", ["1"], null));
        }

        [Fact]
        public void AmbiguousLiteralsAreNotReported()
        {
            var detected = new List<CommandExecutionInfo>();
            var context = CreateContext(detected);

            Execute(context, "SELECT 'a\\'b' FROM T WHERE A = 1");
            Execute(context, "SELECT 'a\\'b' FROM T WHERE A = 2");
            Assert.Empty(detected);
        }

        [Fact]
        public void StoredProceduresAreNotReported()
        {
            var detected = new List<CommandExecutionInfo>();
            var context = CreateContext(detected);

            // Text として扱えば同じ形でリテラルだけが違うコマンドテキスト。
            Execute(context, "Proc 1", CommandType.StoredProcedure);
            Execute(context, "Proc 2", CommandType.StoredProcedure);
            Assert.Empty(detected);

            // ストアドプロシージャの値は覚えていないため、同じ形の Text の最初の実行も通知しない。
            Execute(context, "Proc 3");
            Assert.Empty(detected);
        }

        [Fact]
        public void FoldedInListsWithDifferentLiteralsAreReported()
        {
            var detected = new List<CommandExecutionInfo>();
            var context = CreateContext(detected);

            Execute(context, "SELECT A FROM T WHERE Id IN (1, 2)");
            Execute(context, "SELECT A FROM T WHERE Id IN (1, 2)");
            Assert.Empty(detected);

            // 要素数の違いも、リテラルの値の違いとみなす。
            Execute(context, "SELECT A FROM T WHERE Id IN (1)");
            Assert.Single(detected);
        }

        [Fact]
        public void NotReportedWhenDetectionIsDisabled()
        {
            var detected = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler { LiteralInsteadOfParameterDetected = details => detected.Add(details.ExecutionInfo) };
            var store = new TracingContextStore(handler, new DataAccessTracingOptions());
            Assert.Null(store.Current.LiteralVariationTracker);

            Execute(store.Current, "SELECT A FROM T WHERE Id = 1");
            Execute(store.Current, "SELECT A FROM T WHERE Id = 2");
            Assert.Empty(detected);
        }

        [Fact]
        public void NotReportedWhenOnlyCommandTextValidationIsEnabled()
        {
            var detected = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler
            {
                LiteralInsteadOfParameterDetected = details => detected.Add(details.ExecutionInfo),
                CommandTextIssueDetected = _ => { },
            };
            var store = new TracingContextStore(handler, new DataAccessTracingOptions { IsCommandTextValidationEnabled = true });
            Assert.Null(store.Current.LiteralVariationTracker);

            Execute(store.Current, "SELECT A FROM T WHERE Id = 1");
            Execute(store.Current, "SELECT A FROM T WHERE Id = 2");
            Assert.Empty(detected);
        }

        [Fact]
        public void ReportedWhenCommandTextValidationIsDisabled()
        {
            var detected = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler { LiteralInsteadOfParameterDetected = details => detected.Add(details.ExecutionInfo) };
            var store = new TracingContextStore(handler, new DataAccessTracingOptions { IsLiteralInsteadOfParameterDetectionEnabled = true });
            Assert.False(store.Current.IsCommandTextValidationEnabled);

            Execute(store.Current, "SELECT A FROM T WHERE Id = 1");
            Execute(store.Current, "SELECT A FROM T WHERE Id = 2");
            Assert.Single(detected);
        }

        [Fact]
        public void TrackerIsSharedAcrossParameterValidationCopies()
        {
            var detected = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler { LiteralInsteadOfParameterDetected = details => detected.Add(details.ExecutionInfo) };
            var store = new TracingContextStore(handler, new DataAccessTracingOptions { IsLiteralInsteadOfParameterDetectionEnabled = true });
            var tracker = Assert.IsType<LiteralVariationTracker>(store.Current.LiteralVariationTracker);

            Execute(store.Current, "SELECT A FROM T WHERE Id = 1");
            store.IsParameterValidationEnabled = true;
            Assert.Same(tracker, store.Current.LiteralVariationTracker);

            Execute(store.Current, "SELECT A FROM T WHERE Id = 2");
            Assert.Single(detected);
        }

        [Fact]
        public void ReportedEvenWhenCommandTextValidationReportsAnotherReason()
        {
            var events = new List<string>();
            var handler = new TestTraceHandler
            {
                LiteralInsteadOfParameterDetected = _ => events.Add("Literal"),
                CommandTextIssueDetected = details => events.Add(details.Reason.ToString()),
            };
            var context = new TracingContext(handler, isCommandTextValidationEnabled: true, literalVariationTracker: new());

            Execute(context, "SELECT A FROM T WHERE Id = 1 AND 1 = 1");
            Execute(context, "SELECT A FROM T WHERE Id = 2 AND 1 = 1");

            // 検証とは独立して、検証の通知の後に検出する。
            Assert.Equal(new[] { "AlwaysTrueCondition", "AlwaysTrueCondition", "Literal" }, events);
        }

        [Fact]
        public void ReportedEvenWhenAllCommandTextReasonsAreSuppressed()
        {
            var events = new List<string>();
            var handler = new TestTraceHandler
            {
                LiteralInsteadOfParameterDetected = _ => events.Add("Literal"),
                CommandTextIssueDetected = details => events.Add(details.Reason.ToString()),
            };
            var store = new TracingContextStore(handler, new DataAccessTracingOptions
            {
                IsCommandTextValidationEnabled = true,
                IsLiteralInsteadOfParameterDetectionEnabled = true,
                ValidationSuppressedCommandTextReasons = Enum.GetValues(typeof(CommandTextIssue)).Cast<CommandTextIssue>().ToArray(),
            });

            Execute(store.Current, "SELECT A FROM T WHERE Id = 1 AND 1 = 1");
            Execute(store.Current, "SELECT A FROM T WHERE Id = 2 AND 1 = 1");

            // 検証の理由をすべて抑止した場合の早期リターンでも、検出は行う。
            Assert.Equal(new[] { "Literal" }, events);
        }

        [Fact]
        public void TrackerDoesNotAddShapesBeyondCapacity()
        {
            // 上限は 10,000 件で、すぐに埋まるため定数のまま確認する。
            var tracker = new LiteralVariationTracker();
            for (int i = 0; i < LiteralVariationTracker.Capacity; i++)
                Assert.False(tracker.TryReport($"SELECT {i} FROM T WHERE Id = ?", ["1"], null));

            // 上限に達した後の新しい形は覚えない。
            Assert.False(tracker.TryReport("SELECT A FROM T WHERE Id = ?", ["1"], null));
            Assert.False(tracker.TryReport("SELECT A FROM T WHERE Id = ?", ["2"], null));

            // 覚えている形は引き続き判定する。
            Assert.True(tracker.TryReport("SELECT 0 FROM T WHERE Id = ?", ["2"], null));
        }

        [Fact]
        public void TrackerComparesLiteralsOrdinallyIncludingCount()
        {
            var tracker = new LiteralVariationTracker();
            Assert.False(tracker.TryReport("SELECT A FROM T WHERE B = ?", ["'a'"], null));
            Assert.False(tracker.TryReport("SELECT A FROM T WHERE B = ?", ["'a'"], null));
            Assert.True(tracker.TryReport("SELECT A FROM T WHERE B = ?", ["'A'"], null));

            Assert.False(tracker.TryReport("SELECT A FROM T WHERE B IN (?)", ["1", "2"], null));
            Assert.True(tracker.TryReport("SELECT A FROM T WHERE B IN (?)", ["1", "2", "3"], null));
        }

        [Fact]
        public void DetectedCommandsAreListedInDetectionOrder()
        {
            var detected = new List<CommandExecutionInfo>();
            var tracker = new LiteralVariationTracker();
            var context = CreateContext(detected, tracker);
            Assert.Empty(tracker.GetDetectedCommands());

            Execute(context, "SELECT A FROM T WHERE Id = 1");
            Execute(context, "SELECT B FROM T WHERE Id = 1");
            Execute(context, "SELECT B FROM T WHERE Id = 2");
            Execute(context, "SELECT A FROM T WHERE Id = 2");
            // 同じ形は 1 回だけ一覧に加える。
            Execute(context, "SELECT A FROM T WHERE Id = 3");

            Assert.Equal(new[] { "SELECT B FROM T WHERE Id = ?", "SELECT A FROM T WHERE Id = ?" },
                tracker.GetDetectedCommands().Select(c => c.CommandShape));
        }

        [Fact]
        public void DetectedCommandHasCallerMethodNameAndDetectedAt()
        {
            var detected = new List<CommandExecutionInfo>();
            var tracker = new LiteralVariationTracker();
            var context = CreateContext(detected, tracker);
            var callerMethod = typeof(LiteralInsteadOfParameterTest).GetMethod(nameof(DetectedCommandHasCallerMethodNameAndDetectedAt))!;

            Execute(context, "SELECT A FROM T WHERE Id = 1");
            var before = DateTimeOffset.Now;
            CreateInfo(context, "SELECT A FROM T WHERE Id = 2", callerMethod: callerMethod).Begin();
            var after = DateTimeOffset.Now;

            var command = Assert.Single(tracker.GetDetectedCommands());
            Assert.Equal("SELECT A FROM T WHERE Id = ?", command.CommandShape);
            Assert.Equal("DataAccessTracing.Tests.LiteralInsteadOfParameterTest.DetectedCommandHasCallerMethodNameAndDetectedAt", command.CallerMethodName);
            Assert.InRange(command.DetectedAt, before, after);
        }

        [Fact]
        public void DetectedCommandHasNullCallerMethodNameWhenCallerIsNotCaptured()
        {
            var detected = new List<CommandExecutionInfo>();
            var tracker = new LiteralVariationTracker();
            var context = CreateContext(detected, tracker);

            Execute(context, "SELECT A FROM T WHERE Id = 1");
            Execute(context, "SELECT A FROM T WHERE Id = 2");

            Assert.Null(Assert.Single(tracker.GetDetectedCommands()).CallerMethodName);
        }

        [Fact]
        public void DetectedCommandIsListedEvenWhenHandlerThrows()
        {
            var tracker = new LiteralVariationTracker();
            LiteralInsteadOfParameterCommand[]? listedInHandler = null;
            var handler = new TestTraceHandler
            {
                LiteralInsteadOfParameterDetected = _ =>
                {
                    // 通知の前に一覧へ加えているため、ハンドラーの中でも取得できる。
                    listedInHandler = tracker.GetDetectedCommands();
                    throw new InvalidOperationException();
                },
            };
            var context = new TracingContext(handler, literalVariationTracker: tracker);

            Execute(context, "SELECT A FROM T WHERE Id = 1");
            Assert.Throws<InvalidOperationException>(() => Execute(context, "SELECT A FROM T WHERE Id = 2"));

            Assert.Equal("SELECT A FROM T WHERE Id = ?", Assert.Single(Assert.IsType<LiteralInsteadOfParameterCommand[]>(listedInHandler)).CommandShape);
            Assert.Single(tracker.GetDetectedCommands());
        }

        [Fact]
        public void GetDetectedCommandsReturnsSnapshot()
        {
            var detected = new List<CommandExecutionInfo>();
            var tracker = new LiteralVariationTracker();
            var context = CreateContext(detected, tracker);

            Execute(context, "SELECT A FROM T WHERE Id = 1");
            Execute(context, "SELECT A FROM T WHERE Id = 2");
            var snapshot = tracker.GetDetectedCommands();

            Execute(context, "SELECT B FROM T WHERE Id = 1");
            Execute(context, "SELECT B FROM T WHERE Id = 2");

            Assert.Single(snapshot);
            Assert.Equal(2, tracker.GetDetectedCommands().Length);
        }

        [Fact]
        public void FactoryReturnsDetectedCommands()
        {
            var handler = new TestTraceHandler { LiteralInsteadOfParameterDetected = _ => { } };
            var factory = new TracingProviderFactory(new TestProviderFactory(), new DataAccessTracingOptions
            {
                TraceHandler = handler,
                IsLiteralInsteadOfParameterDetectionEnabled = true,
            });

            Execute(factory.ContextStore.Current, "SELECT A FROM T WHERE Id = 1");
            // パラメーター検証の切り替えで複製した context でも、同じ一覧に加える。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Execute(factory.ContextStore.Current, "SELECT A FROM T WHERE Id = 2");

            Assert.Equal("SELECT A FROM T WHERE Id = ?", Assert.Single(factory.GetLiteralInsteadOfParameterCommands()).CommandShape);
        }

        [Fact]
        public void FactoryReturnsEmptyWhenDetectionIsDisabled()
        {
            var factory = new TracingProviderFactory(new TestProviderFactory(), new DataAccessTracingOptions { TraceHandler = new TestTraceHandler() });

            Execute(factory.ContextStore.Current, "SELECT A FROM T WHERE Id = 1");
            Execute(factory.ContextStore.Current, "SELECT A FROM T WHERE Id = 2");

            Assert.Empty(factory.GetLiteralInsteadOfParameterCommands());
        }

#if LIBRARY_NET
        [Fact]
        public void DataSourceReturnsDetectedCommands()
        {
            using var inner = new TestDataSource();
            using var dataSource = new TracingDataSource(inner, new DataAccessTracingOptions
            {
                TraceHandler = CreateExecutionHandler(),
                IsLiteralInsteadOfParameterDetectionEnabled = true,
            });

            ExecuteNonQuery(dataSource, "SELECT A FROM T WHERE Id = 1");
            ExecuteNonQuery(dataSource, "SELECT A FROM T WHERE Id = 2");

            Assert.Equal("SELECT A FROM T WHERE Id = ?", Assert.Single(dataSource.GetLiteralInsteadOfParameterCommands()).CommandShape);
        }

        [Fact]
        public void DataSourceCreatedByFactorySharesDetectedCommands()
        {
            var factory = new TracingProviderFactory(new TestProviderFactory(), new DataAccessTracingOptions
            {
                TraceHandler = CreateExecutionHandler(),
                IsLiteralInsteadOfParameterDetectionEnabled = true,
            });
            using var inner = new TestDataSource();
            using var dataSource = new TracingDataSource(inner, factory);

            Execute(factory.ContextStore.Current, "SELECT A FROM T WHERE Id = 1");
            ExecuteNonQuery(dataSource, "SELECT A FROM T WHERE Id = 2");

            Assert.Single(dataSource.GetLiteralInsteadOfParameterCommands());
            Assert.Single(factory.GetLiteralInsteadOfParameterCommands());
        }

        private static TestTraceHandler CreateExecutionHandler() => new()
        {
            ConnectionOpened = _ => { },
            ConnectionClosed = _ => { },
            CommandExecuting = _ => { },
            CommandExecuted = _ => { },
            LiteralInsteadOfParameterDetected = _ => { },
        };

        private static void ExecuteNonQuery(TracingDataSource dataSource, string commandText)
        {
            using var connection = dataSource.OpenConnection();
            using var command = connection.CreateCommand();
            command.CommandText = commandText;
            // TestCommand の CommandType の既定値は Text ではないため、明示する。
            command.CommandType = CommandType.Text;
            command.ExecuteNonQuery();
        }

        [Fact]
        public void BatchCommandsAreTracked()
        {
            var detected = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                LiteralInsteadOfParameterDetected = details => detected.Add(details.ExecutionInfo),
            };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, new TracingContext(handler, literalVariationTracker: new()), null);
            batch.BatchCommands.Add(new TestBatchCommand { CommandText = "UPDATE T SET A = 1 WHERE Id = 1" });
            batch.BatchCommands.Add(new TestBatchCommand { CommandText = "UPDATE T SET A = 1 WHERE Id = 2" });
            batch.ExecuteNonQuery();

            Assert.Equal("UPDATE T SET A = 1 WHERE Id = 2", Assert.Single(detected).CommandText);
        }
#endif
    }
}
