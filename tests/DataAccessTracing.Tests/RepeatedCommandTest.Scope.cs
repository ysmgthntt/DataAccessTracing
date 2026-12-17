using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class RepeatedCommandTest
    {
        // ---- スコープ ----

        [Fact]
        public void QueryPerOpenCloseIsDetectedOnlyInScope()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context, open: false);

            void OpenExecuteClose()
            {
                connection.Open();
                ExecuteScalar(connection, "SELECT A FROM T WHERE Id = @Id");
                connection.Close();
            }

            OpenExecuteClose();
            OpenExecuteClose();
            Assert.Empty(detected);

            using (var scope = DataAccessTrace.BeginScope("Request"))
            {
                OpenExecuteClose();
                Assert.Empty(detected);
                OpenExecuteClose();
                var details = Assert.Single(detected);
                Assert.Same(scope, details.Scope);
                Assert.Equal(2, details.ExecutionCount);
            }
        }

        [Fact]
        public void FillOnClosedConnectionIsDetectedOnlyInScope()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection() { ExecuteReaderDataTable = new DataTable() };
            using var connection = CreateConnection(innerConnection, context, open: false);

            // DataAdapter は閉じた接続を実行の中で開くため、実行の前に接続単位では数えられない。
            Fill(connection, context, "SELECT A FROM T");
            Fill(connection, context, "SELECT A FROM T");
            Assert.Empty(detected);

            using var scope = DataAccessTrace.BeginScope();
            Fill(connection, context, "SELECT A FROM T");
            Fill(connection, context, "SELECT A FROM T");
            Assert.Same(scope, Assert.Single(detected).Scope);
        }

#if LIBRARY_NET
        [Fact]
        public void DataSourceCommandIsDetectedOnlyInScope()
        {
            var detected = new List<RepeatedCommandDetails>();
            var options = new DataAccessTracingOptions { TraceHandler = CreateTraceHandler(detected.Add), RepeatedCommandThreshold = 2 };
            // DbDataSource の既定のコマンドは、実行ごとに内部で接続を開いて閉じる。
            using var innerDataSource = new DefaultTestDataSource();
            using var dataSource = new TracingDataSource(innerDataSource, options);

            void Execute()
            {
                using var command = dataSource.CreateCommand("SELECT A FROM T");
                command.ExecuteScalar();
            }

            Execute();
            Execute();
            Assert.Empty(detected);

            using var scope = DataAccessTrace.BeginScope();
            Execute();
            Execute();
            var details = Assert.Single(detected);
            Assert.Same(scope, details.Scope);
            Assert.Null(details.ExecutionInfo.ConnectionInfo);
        }
#endif

        [Fact]
        public void ScopeCountIsSeparateFromConnectionCount()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            // スコープの中では接続単位で数えず、スコープの外ではスコープで数えた分を含めない。
            ExecuteScalar(connection, "SELECT A FROM T");
            using (DataAccessTrace.BeginScope())
                ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Empty(detected);

            ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Null(Assert.Single(detected).Scope);
        }

        [Fact]
        public void NotifiedOnceInScopeAfterReachingFirstThreshold()
        {
            // 閾値の異なるコンテキストのクエリを同じスコープで数えても、形ごとの通知は 1 回だけ。
            var detected = new List<RepeatedCommandDetails>();
            var handler = CreateTraceHandler(detected.Add);
            using var innerA = new TestConnection();
            using var connectionA = CreateConnection(innerA, new TracingContext(handler, repeatedCommandThreshold: 2));
            using var innerB = new TestConnection();
            using var connectionB = CreateConnection(innerB, new TracingContext(handler, repeatedCommandThreshold: 3));

            using var scope = DataAccessTrace.BeginScope();
            ExecuteScalar(connectionA, "SELECT A FROM T");
            ExecuteScalar(connectionA, "SELECT A FROM T");
            Assert.Equal(2, Assert.Single(detected).ExecutionCount);

            ExecuteScalar(connectionB, "SELECT A FROM T");
            Assert.Single(detected);
        }

        [Fact]
        public void NotifiedInScopeWhenCountAlreadyExceedsLowerThreshold()
        {
            // 低い閾値のコンテキストで実行した時点で、回数がすでに閾値を超えていても 1 回通知する。
            var detected = new List<RepeatedCommandDetails>();
            var handler = CreateTraceHandler(detected.Add);
            using var innerA = new TestConnection();
            // 3 回目では A の閾値に達しないため、実行したコマンドの閾値 (B) で判定した場合だけ通知される。
            using var connectionA = CreateConnection(innerA, new TracingContext(handler, repeatedCommandThreshold: 5));
            using var innerB = new TestConnection();
            using var connectionB = CreateConnection(innerB, new TracingContext(handler, repeatedCommandThreshold: 2));

            using var scope = DataAccessTrace.BeginScope();
            ExecuteScalar(connectionA, "SELECT A FROM T");
            ExecuteScalar(connectionA, "SELECT A FROM T");
            Assert.Empty(detected);

            ExecuteScalar(connectionB, "SELECT A FROM T");
            var details = Assert.Single(detected);
            Assert.Equal(3, details.ExecutionCount);
            Assert.Same(connectionB.Info, details.ExecutionInfo.ConnectionInfo);

            // 通知済みのため、 B の閾値を超えても、 A の閾値 (5 回目) に達しても通知しない。
            ExecuteScalar(connectionB, "SELECT A FROM T");
            ExecuteScalar(connectionA, "SELECT A FROM T");
            Assert.Single(detected);
        }

        [Fact]
        public void NestedScopeCountsOnlyInInnermostScope()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            using var outer = DataAccessTrace.BeginScope("Outer");
            ExecuteScalar(connection, "SELECT A FROM T");
            using (var inner = DataAccessTrace.BeginScope("Inner"))
            {
                ExecuteScalar(connection, "SELECT A FROM T");
                ExecuteScalar(connection, "SELECT A FROM T");
                Assert.Empty(detected);
                ExecuteScalar(connection, "SELECT A FROM T");
                Assert.Same(inner, Assert.Single(detected).Scope);
            }

            // 内側のスコープで数えた分は、外側のスコープに含めない。
            ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Single(detected);
            ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Equal(2, detected.Count);
            Assert.Same(outer, detected[1].Scope);
            Assert.Equal(3, detected[1].ExecutionCount);
        }

        [Fact]
#if !NET35
        public async Task DisposedScopeIsNotCounted()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            var started = new TaskCompletionSource<bool>();

            Task task;
            using (DataAccessTrace.BeginScope())
            {
                // スコープの破棄後も、スコープを引き継いだ処理 (Fire-and-forget など) が続く場合。
                task = Task.Run(async () =>
                {
                    await started.Task;
                    ExecuteScalar(connection, "SELECT A FROM T");
                    ExecuteScalar(connection, "SELECT A FROM T");
                    ExecuteScalar(connection, "SELECT A FROM T");
                }, TestContext.Current.CancellationToken);
            }
            started.SetResult(true);
            await task;

            // 破棄済みのスコープでは、開いている接続の単位にも戻さずに数えない。
            Assert.Empty(detected);
            Assert.Null(connection.Info.GetPrivateFieldValue<object>("_repeatedCommandCounter"));
        }
#else
        public void DisposedScopeIsNotCounted() { }
#endif

        [Fact]
#if !NET35
        public async Task ParallelQueriesInScopeAreNotifiedOnce()
        {
            var detected = new List<RepeatedCommandDetails>();
            var traceHandler = CreateTraceHandler(details =>
            {
                lock (detected)
                    detected.Add(details);
            });
            var context = new TracingContext(traceHandler, repeatedCommandThreshold: 2);
            const int Count = 20;

            using var scope = DataAccessTrace.BeginScope();
            // 接続ごとには 1 回ずつのため、スコープで数えた場合だけ検出される。
            await Task.WhenAll(Enumerable.Range(0, Count).Select(_ => Task.Run(() =>
            {
                using var innerConnection = new TestConnection();
                using var connection = CreateConnection(innerConnection, context);
                ExecuteScalar(connection, "SELECT A FROM T WHERE Id = @Id");
            }, TestContext.Current.CancellationToken)));

            var details = Assert.Single(detected);
            Assert.Same(scope, details.Scope);
            Assert.Equal(2, details.ExecutionCount);
        }
#else
        public void ParallelQueriesInScopeAreNotifiedOnce() { }
#endif
    }
}
