using System.Data;
using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Formatting;
using DataAccessTracing.Internal;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class LiteralInsteadOfParameterTest
    {
        private static TracingContext CreateContext(List<ProblematicCommandTextReason> detected, ValidationSuppression? suppression = null,
            LiteralVariationTracker? tracker = null)
            => new(new TestTraceHandler { ProblematicCommandTextDetected = details => detected.Add(details.Reason) },
                isCommandTextValidationEnabled: true, validationSuppression: suppression, literalVariationTracker: tracker ?? new());

        private static CommandExecutionInfo CreateInfo(TracingContext context, string commandText, CommandType commandType = CommandType.Text,
            MethodBase? callerMethod = null)
            => new(new CommandInfo(context), null, null, commandText, commandType, new TestParameterCollection(),
                "ExecuteNonQuery", callerMethod, context, SystemStopwatch.Factory());

        private static void Execute(TracingContext context, string commandText, CommandType commandType = CommandType.Text, MethodBase? callerMethod = null)
            => CreateInfo(context, commandText, commandType, callerMethod).Begin();

        [Fact]
        public void SameLiteralValuesAreNotReported()
        {
            var detected = new List<ProblematicCommandTextReason>();
            var context = CreateContext(detected);

            Execute(context, "SELECT A FROM T WHERE Status = 'A' AND Id = 1");
            Execute(context, "SELECT A FROM T WHERE Status = 'A' AND Id = 1");
            Execute(context, "SELECT A FROM T WHERE Status = 'A' AND Id = 1");

            Assert.Empty(detected);
        }

        [Fact]
        public void DifferentLiteralValuesAreReportedOncePerShape()
        {
            var detected = new List<ProblematicCommandTextReason>();
            var context = CreateContext(detected);

            Execute(context, "SELECT A FROM T WHERE Id = 1");
            Assert.Empty(detected);

            Execute(context, "SELECT A FROM T WHERE Id = 2");
            Assert.Equal(ProblematicCommandTextReason.LiteralInsteadOfParameter, Assert.Single(detected));

            // 同じ形は 1 回だけ通知する。
            Execute(context, "SELECT A FROM T WHERE Id = 3");
            Execute(context, "SELECT A FROM T WHERE Id = 1");
            Assert.Single(detected);
        }

        [Fact]
        public void DifferentShapesAreTrackedIndependently()
        {
            var detected = new List<ProblematicCommandTextReason>();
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
            var detected = new List<ProblematicCommandTextReason>();
            var tracker = new LiteralVariationTracker();
            var context = CreateContext(detected, tracker: tracker);

            Execute(context, "SELECT A FROM T");
            Execute(context, "SELECT A FROM T WHERE Id = @Id");
            Execute(context, "SELECT A FROM T WHERE Id = @Id");
            Execute(context, "SELECT A FROM T WHERE Id IN (@Ids1, @Ids2)");
            Execute(context, "SELECT A FROM T WHERE Id IN (@Ids1)");
            Assert.Empty(detected);

            // 形にリテラルがないコマンドは覚えない (覚えていれば、リテラルの個数が違うため true になる)。
            Assert.False(tracker.TryReport("SELECT A FROM T", ["1"]));
        }

        [Fact]
        public void AmbiguousLiteralsAreNotReported()
        {
            var detected = new List<ProblematicCommandTextReason>();
            var context = CreateContext(detected);

            Execute(context, "SELECT 'a\\'b' FROM T WHERE A = 1");
            Execute(context, "SELECT 'a\\'b' FROM T WHERE A = 2");
            Assert.Empty(detected);
        }

        [Fact]
        public void StoredProceduresAreNotReported()
        {
            var detected = new List<ProblematicCommandTextReason>();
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
        public void CommandTextHashSuppressesOnlyThatText()
        {
            var detected = new List<ProblematicCommandTextReason>();
            string hash = CreateInfo(CreateContext(detected), "SELECT A FROM T WHERE Id = 2").CommandTextHash;
            var suppression = new ValidationSuppression(ValidationSuppression.CreateCommandTextHashes([hash], "hashes"), [], [], []);
            var context = CreateContext(detected, suppression);

            Execute(context, "SELECT A FROM T WHERE Id = 1");
            Execute(context, "SELECT A FROM T WHERE Id = 2");
            Assert.Empty(detected);

            // ハッシュはリテラルの値ごとに変わるため、別の値のコマンドは抑止されない。
            Execute(context, "SELECT A FROM T WHERE Id = 3");
            Assert.Equal(ProblematicCommandTextReason.LiteralInsteadOfParameter, Assert.Single(detected));
        }

        [Fact]
        public void FoldedInListsWithDifferentLiteralsAreReported()
        {
            var detected = new List<ProblematicCommandTextReason>();
            var context = CreateContext(detected);

            Execute(context, "SELECT A FROM T WHERE Id IN (1, 2)");
            Execute(context, "SELECT A FROM T WHERE Id IN (1, 2)");
            Assert.Empty(detected);

            // 要素数の違いも、リテラルの値の違いとみなす。
            Execute(context, "SELECT A FROM T WHERE Id IN (1)");
            Assert.Equal(ProblematicCommandTextReason.LiteralInsteadOfParameter, Assert.Single(detected));
        }

        [Fact]
        public void NotReportedWhenCommandTextValidationIsDisabled()
        {
            var detected = new List<ProblematicCommandTextReason>();
            var handler = new TestTraceHandler { ProblematicCommandTextDetected = details => detected.Add(details.Reason) };
            var store = new TracingContextStore(handler, new DataAccessTracingOptions());
            Assert.Null(store.Current.LiteralVariationTracker);

            Execute(store.Current, "SELECT A FROM T WHERE Id = 1");
            Execute(store.Current, "SELECT A FROM T WHERE Id = 2");
            Assert.Empty(detected);
        }

        [Fact]
        public void TrackerIsSharedAcrossParameterValidationCopies()
        {
            var detected = new List<ProblematicCommandTextReason>();
            var handler = new TestTraceHandler { ProblematicCommandTextDetected = details => detected.Add(details.Reason) };
            var store = new TracingContextStore(handler, new DataAccessTracingOptions { IsCommandTextValidationEnabled = true });
            var tracker = Assert.IsType<LiteralVariationTracker>(store.Current.LiteralVariationTracker);

            Execute(store.Current, "SELECT A FROM T WHERE Id = 1");
            store.IsParameterValidationEnabled = true;
            Assert.Same(tracker, store.Current.LiteralVariationTracker);

            Execute(store.Current, "SELECT A FROM T WHERE Id = 2");
            Assert.Equal(ProblematicCommandTextReason.LiteralInsteadOfParameter, Assert.Single(detected));
        }

        [Fact]
        public void SuppressedByReasonWithoutTracking()
        {
            var detected = new List<ProblematicCommandTextReason>();
            var tracker = new LiteralVariationTracker();
            var suppression = new ValidationSuppression([], [], [],
                ValidationSuppression.CreateProblematicCommandTextReasons([ProblematicCommandTextReason.LiteralInsteadOfParameter], "reasons"));
            var context = CreateContext(detected, suppression, tracker);

            Execute(context, "SELECT A FROM T WHERE Id = 1");
            Execute(context, "SELECT A FROM T WHERE Id = 2");
            Assert.Empty(detected);

            // 抑止されている場合は値を覚えない。
            Assert.False(tracker.TryReport(CommandShape.Create("SELECT A FROM T WHERE Id = 3").Text, ["3"]));
            Assert.True(tracker.TryReport(CommandShape.Create("SELECT A FROM T WHERE Id = 4").Text, ["4"]));
        }

        [Fact]
        public void SuppressedByCallerMethod()
        {
            var detected = new List<ProblematicCommandTextReason>();
            var callerMethod = typeof(LiteralInsteadOfParameterTest).GetMethod(nameof(SuppressedByCallerMethod))!;
            string methodName = $"{typeof(LiteralInsteadOfParameterTest).FullName}.{nameof(SuppressedByCallerMethod)}";
            var suppression = new ValidationSuppression([],
                ValidationSuppression.CreateCallerMethods([$"{methodName}:{nameof(ProblematicCommandTextReason.LiteralInsteadOfParameter)}"], "methods"),
                [], []);
            var context = CreateContext(detected, suppression);

            Execute(context, "SELECT A FROM T WHERE Id = 1", callerMethod: callerMethod);
            Execute(context, "SELECT A FROM T WHERE Id = 2", callerMethod: callerMethod);
            Assert.Empty(detected);

            // 抑止していない呼び出し元は通知される。
            Execute(context, "SELECT A FROM T WHERE Id = 3");
            Execute(context, "SELECT A FROM T WHERE Id = 4");
            Assert.Equal(ProblematicCommandTextReason.LiteralInsteadOfParameter, Assert.Single(detected));
        }

        [Fact]
        public void ReasonNameCanBeParsedForSuppression()
        {
            Assert.True(ValidationSuppression.TryParseProblematicCommandTextReason("literalinsteadofparameter", out var reason));
            Assert.Equal(ProblematicCommandTextReason.LiteralInsteadOfParameter, reason);
        }

        [Fact]
        public void NotReportedWhenAnotherReasonIsReportedInSameExecution()
        {
            var detected = new List<ProblematicCommandTextReason>();
            var tracker = new LiteralVariationTracker();
            var context = CreateContext(detected, tracker: tracker);

            Execute(context, "SELECT A FROM T WHERE Id = 1 AND 1 = 1");
            Execute(context, "SELECT A FROM T WHERE Id = 2 AND 1 = 1");
            Assert.Equal(new[] { ProblematicCommandTextReason.AlwaysTrueCondition, ProblematicCommandTextReason.AlwaysTrueCondition }, detected);

            // ほかの理由を通知した実行の値は覚えない。
            string shapeText = CommandShape.Create("SELECT A FROM T WHERE Id = 1 AND 1 = 1").Text;
            Assert.False(tracker.TryReport(shapeText, ["3", "1", "1"]));
            Assert.True(tracker.TryReport(shapeText, ["4", "1", "1"]));
        }

        [Fact]
        public void DefaultHandlerThrowsProblematicCommandTextException()
        {
            var context = new TracingContext(new DefaultDataAccessTraceHandler(), isCommandTextValidationEnabled: true, literalVariationTracker: new());

            Execute(context, "SELECT A FROM T WHERE Id = 1");
            var info = CreateInfo(context, "SELECT A FROM T WHERE Id = 2");
            var ex = Assert.Throws<ProblematicCommandTextException>(() => info.Begin());
            Assert.Equal(ProblematicCommandTextReason.LiteralInsteadOfParameter, ex.Reason);
            Assert.Same(info, ex.ExecutionInfo);
            Assert.Equal("The command text has the same shape as an earlier command but different literal values. Use parameters instead of embedding values."
                + $" (CommandText hash: {info.CommandTextHash})", ex.Message);

            // 報告済みの形は、例外の後も通知しない。
            Execute(context, "SELECT A FROM T WHERE Id = 3");
        }

        [Fact]
        public void TrackerDoesNotAddShapesBeyondCapacity()
        {
            // 上限は 10,000 件で、すぐに埋まるため定数のまま確認する。
            var tracker = new LiteralVariationTracker();
            for (int i = 0; i < LiteralVariationTracker.Capacity; i++)
                Assert.False(tracker.TryReport($"SELECT {i} FROM T WHERE Id = ?", ["1"]));

            // 上限に達した後の新しい形は覚えない。
            Assert.False(tracker.TryReport("SELECT A FROM T WHERE Id = ?", ["1"]));
            Assert.False(tracker.TryReport("SELECT A FROM T WHERE Id = ?", ["2"]));

            // 覚えている形は引き続き判定する。
            Assert.True(tracker.TryReport("SELECT 0 FROM T WHERE Id = ?", ["2"]));
        }

        [Fact]
        public void TrackerComparesLiteralsOrdinallyIncludingCount()
        {
            var tracker = new LiteralVariationTracker();
            Assert.False(tracker.TryReport("SELECT A FROM T WHERE B = ?", ["'a'"]));
            Assert.False(tracker.TryReport("SELECT A FROM T WHERE B = ?", ["'a'"]));
            Assert.True(tracker.TryReport("SELECT A FROM T WHERE B = ?", ["'A'"]));

            Assert.False(tracker.TryReport("SELECT A FROM T WHERE B IN (?)", ["1", "2"]));
            Assert.True(tracker.TryReport("SELECT A FROM T WHERE B IN (?)", ["1", "2", "3"]));
        }

#if LIBRARY_NET
        [Fact]
        public void BatchCommandsAreTracked()
        {
            var detected = new List<ProblematicCommandTextReason>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                ProblematicCommandTextDetected = details => detected.Add(details.Reason),
            };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, new TracingContext(handler, isCommandTextValidationEnabled: true, literalVariationTracker: new()), null);
            batch.BatchCommands.Add(new TestBatchCommand { CommandText = "UPDATE T SET A = 1 WHERE Id = 1" });
            batch.BatchCommands.Add(new TestBatchCommand { CommandText = "UPDATE T SET A = 1 WHERE Id = 2" });
            batch.ExecuteNonQuery();

            Assert.Equal(ProblematicCommandTextReason.LiteralInsteadOfParameter, Assert.Single(detected));
        }
#endif
    }
}
