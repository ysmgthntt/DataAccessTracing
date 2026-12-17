using System.Collections;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Formatting;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    // ScopeResolver はグローバルな設定のため、このテストでは設定せず、BeginScope だけを使う。
    public class RepeatedCommandTest
    {
        private static TestTraceHandler CreateTraceHandler(Action<RepeatedCommandDetails> detected)
            => new()
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                DataReaderClosed = (_) => { },
                RepeatedCommandDetected = detected,
            };

        private static TracingConnection CreateConnection(TestConnection innerConnection, TracingContext context, bool open = true)
        {
            var connection = new TracingConnection(innerConnection, context, null);
            connection.ConnectionString = "test";
            if (open)
                connection.Open();
            return connection;
        }

        private static void ExecuteScalar(DbConnection connection, string commandText, CommandType commandType = CommandType.Text)
        {
            using var command = connection.CreateCommand();
            command.CommandText = commandText;
            command.CommandType = commandType;
            command.ExecuteScalar();
        }

        private static void ExecuteScalar(DbConnection connection, string commandText, Action<DbCommand> addParameters, CommandType commandType = CommandType.Text)
        {
            using var command = connection.CreateCommand();
            command.CommandText = commandText;
            command.CommandType = commandType;
            addParameters(command);
            command.ExecuteScalar();
        }

        // 値ごとに @p0, @p1, ... の Int32 の入力パラメーターを追加して実行する。
        // 数値は引用符で囲まずに書式化されるため、値の区切りを確かめられる。
        private static void ExecuteScalarWithValues(DbConnection connection, string commandText, params int[] values)
            => ExecuteScalar(connection, commandText, command =>
            {
                for (int i = 0; i < values.Length; i++)
                    AddParameter(command, $"@p{i}", values[i], DbType.Int32);
            });

        private static void AddParameter(DbCommand command, string name, object? value, DbType dbType = DbType.String, ParameterDirection direction = ParameterDirection.Input)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            parameter.DbType = dbType;
            parameter.Direction = direction;
            command.Parameters.Add(parameter);
        }

        private static void Fill(TracingConnection connection, TracingContext context, string commandText, bool schemaOnly = false)
        {
            using var command = connection.CreateCommand();
            command.CommandText = commandText;
            using var innerAdapter = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(innerAdapter, context) { SelectCommand = command };
            using var ds = new DataSet();
            if (schemaOnly)
                adapter.FillSchema(ds, SchemaType.Source);
            else
                adapter.Fill(ds);
        }

        // ---- 接続単位 (スコープの外) ----

        [Fact]
        public void DetectedPerConnectionOutsideScope()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = @Id");
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = @Id");
            Assert.Empty(detected);

            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = @Id");
            var details = Assert.Single(detected);
            Assert.Equal(3, details.ExecutionCount);
            Assert.Null(details.Scope);
            Assert.Equal("SELECT A FROM T WHERE Id = @Id", details.ExecutionInfo.CommandText);
            Assert.Same(connection.Info, details.ExecutionInfo.ConnectionInfo);
            Assert.Equal(nameof(ExecuteScalar), details.ExecutionInfo.CallerMethod?.Name);

            // 同じ形の通知は、接続を開いている間に 1 回だけ。
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = @Id");
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = @Id");
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = @Id");
            Assert.Single(detected);
        }

        [Fact]
        public void CountIsResetWhenConnectionIsReopened()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T");
            connection.Close();
            Assert.Null(connection.Info.GetPrivateFieldValue<object>("_repeatedCommandCounter"));
            connection.Open();
            ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Empty(detected);

            // 開き直した後も、閾値に達すれば再び通知される。
            ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Single(detected);
            connection.Close();
            connection.Open();
            ExecuteScalar(connection, "SELECT A FROM T");
            ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Equal(2, detected.Count);
        }

        [Fact]
        public void CountIsResetWhenConnectionIsReopenedWithoutClose()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T");
            // Close が通知されずに、再度 Open が通知された場合。
            innerConnection.RaiseStateChange(ConnectionState.Closed, ConnectionState.Open);
            ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Empty(detected);

            ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Single(detected);
        }

        [Fact]
        public void DifferentShapesAreCountedSeparately()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T");
            ExecuteScalar(connection, "SELECT B FROM T");
            // 大文字と小文字の違いも別の形として数える。
            ExecuteScalar(connection, "select a from t");
            Assert.Empty(detected);

            ExecuteScalar(connection, "SELECT B FROM T");
            Assert.Equal("SELECT B FROM T", Assert.Single(detected).ExecutionInfo.CommandText);
        }

        [Fact]
        public void LiteralOnlyDifferencesAreCountedAsSameShape()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = 1");
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = 2");
            Assert.Empty(detected);

            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = 3");
            var details = Assert.Single(detected);
            Assert.Equal(3, details.ExecutionCount);
            Assert.Equal("SELECT A FROM T WHERE Id = 3", details.ExecutionInfo.CommandText);
        }

        [Fact]
        public void NonTextCommandsAreCountedByCommandText()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            // ストアドプロシージャ名などは SQL ではないため、リテラルを置き換えずにそのまま比べる。
            ExecuteScalar(connection, "GetItem 1", CommandType.StoredProcedure);
            ExecuteScalar(connection, "GetItem 2", CommandType.StoredProcedure);
            Assert.Empty(detected);

            ExecuteScalar(connection, "GetItem 2", CommandType.StoredProcedure);
            Assert.Equal("GetItem 2", Assert.Single(detected).ExecutionInfo.CommandText);
        }

        [Fact]
        public void ReaderAndScalarAreCountedTogether()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT A FROM T";
                using var reader = command.ExecuteReader();
            }
            Assert.Empty(detected);

            ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Single(detected);
        }

        [Fact]
        public void NonQueryIsNotCounted()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO T VALUES (@Value)";

            command.ExecuteNonQuery();
            command.ExecuteNonQuery();
            command.ExecuteNonQuery();
            Assert.Empty(detected);
        }

#if LIBRARY_NET
        [Fact]
        public void BatchIsNotCounted()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 1);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            using var scope = DataAccessTrace.BeginScope();

            for (int i = 0; i < 2; i++)
            {
                using var batch = connection.CreateBatch();
                var batchCommand = batch.CreateBatchCommand();
                batchCommand.CommandText = "SELECT A FROM T";
                batch.BatchCommands.Add(batchCommand);
                batch.ExecuteScalar();
            }
            Assert.Empty(detected);
        }
#endif

        [Fact]
        public void NotCountedWithoutThreshold()
        {
            var context = new TracingContext(CreateTraceHandler((_) => Assert.Fail()));
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            using var scope = DataAccessTrace.BeginScope();

            ExecuteScalar(connection, "SELECT A FROM T");
            ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Null(connection.Info.GetPrivateFieldValue<object>("_repeatedCommandCounter"));
            Assert.Null(scope.GetPrivateFieldValue<object>("<RepeatedCommandCounter>k__BackingField"));
        }

        [Fact]
        public void FillOnOpenConnectionIsCounted()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection() { ExecuteReaderDataTable = new DataTable() };
            using var connection = CreateConnection(innerConnection, context);

            Fill(connection, context, "SELECT A FROM T");
            Assert.Empty(detected);

            Fill(connection, context, "SELECT A FROM T");
            var details = Assert.Single(detected);
            Assert.Equal("Fill", details.ExecutionInfo.ExecutionMethodName);
            Assert.Null(details.Scope);
        }

        [Fact]
        public void FillSchemaIsCounted()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            var schema = new DataTable();
            schema.Columns.Add("A", typeof(int));
            using var innerConnection = new TestConnection() { ExecuteReaderDataTable = schema };
            using var connection = CreateConnection(innerConnection, context);

            Fill(connection, context, "SELECT A FROM T", schemaOnly: true);
            Assert.Empty(detected);

            Fill(connection, context, "SELECT A FROM T", schemaOnly: true);
            Assert.Equal("FillSchema", Assert.Single(detected).ExecutionInfo.ExecutionMethodName);
        }

        [Fact]
        public void DataAdapterUpdateIsNotCounted()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            int readerCount = 0;
            using var command = CreateReturningInsertCommand(connection, () => readerCount++);
            using var innerAdapter = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(innerAdapter, context) { InsertCommand = command };
            using var table = CreateTableWithAddedRows(2);

            using var scope = DataAccessTrace.BeginScope();
            adapter.Update(table);
            Assert.Equal(2, readerCount);
            Assert.Empty(detected);

            // Update の後の通常の ExecuteReader は、 Update の分を含めずに数える。
            AssertReaderIsCountedAfterUpdate(command, detected);
        }

        [Fact]
        public void DataAdapterUpdateWithCommandReplacedInRowUpdatingIsNotCounted()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO T VALUES (1)";
            int readerCount = 0;
            using var replacement = CreateReturningInsertCommand(connection, () => readerCount++);
            using var innerAdapter = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(innerAdapter, context) { InsertCommand = command };
            // RowUpdating で、アダプターに設定していないコマンドに差し替えて実行する。
            adapter.RowUpdating += (_, e) => e.Command = replacement;
            using var table = CreateTableWithAddedRows(2);

            using var scope = DataAccessTrace.BeginScope();
            adapter.Update(table);
            Assert.Equal(2, readerCount);
            Assert.Empty(detected);
        }

        [Fact]
        public void CommandRemovedFromAdapterDuringUpdateIsCountedAfterUpdate()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            using var command = CreateReturningInsertCommand(connection, () => { });
            using var innerAdapter = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(innerAdapter, context) { InsertCommand = command };
            // Update の途中でアダプターからコマンドを外しても、 Update の後はコマンドに印が残らない。
            adapter.RowUpdated += (_, _) => adapter.InsertCommand = null;
            using var table = CreateTableWithAddedRows(1);

            using var scope = DataAccessTrace.BeginScope();
            adapter.Update(table);
            Assert.Null(adapter.InsertCommand);
            Assert.Empty(detected);

            AssertReaderIsCountedAfterUpdate(command, detected);
        }

        // 型付き DataSet の TableAdapter と同じく、 INSERT の後に SELECT で返した値を行に反映するコマンド (基底の Update は ExecuteReader で実行する)。
        private static DbCommand CreateReturningInsertCommand(TracingConnection connection, Action executeAction)
        {
            var returned = new DataTable();
            returned.Columns.Add("Value", typeof(string));
            returned.Rows.Add("returned");
            var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO T VALUES (1); SELECT Value FROM T";
            command.UpdatedRowSource = UpdateRowSource.FirstReturnedRecord;
            var innerCommand = (TestCommand)((TracingCommand)command).GetInnerCommand();
            innerCommand.ExecuteReaderDataTable = returned;
            innerCommand.ExecuteAction = executeAction;
            return command;
        }

        private static DataTable CreateTableWithAddedRows(int count)
        {
            var table = new DataTable();
            table.Columns.Add("Value", typeof(string));
            for (int i = 0; i < count; i++)
                table.Rows.Add($"row{i}");
            return table;
        }

        // Update の後の通常の ExecuteReader は、 Update の分を含めずに、閾値 2 で通知される。
        private static void AssertReaderIsCountedAfterUpdate(DbCommand command, List<RepeatedCommandDetails> detected)
        {
            using (command.ExecuteReader())
            {
            }
            Assert.Empty(detected);
            using (command.ExecuteReader())
            {
            }
            var details = Assert.Single(detected);
            Assert.Equal(2, details.ExecutionCount);
            Assert.Equal("ExecuteDbDataReader", details.ExecutionInfo.ExecutionMethodName);
        }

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

        // ---- 通知の順序と例外 ----

        [Fact]
        public void NotifiedAfterExecutingAndBeforeExecution()
        {
            var events = new List<string>();
            TestStopwatch? stopwatch = null;
            CommandExecutionInfo? executionInfo = null;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (_) => events.Add("Executing"),
                CommandExecuted = (info) =>
                {
                    events.Add("Executed");
                    executionInfo = info;
                },
                RepeatedCommandDetected = (_) =>
                {
                    events.Add("Detected");
                    // ハンドラーの処理時間は実行時間に含めない。
                    stopwatch!.Advance(TimeSpan.FromSeconds(1));
                },
            };
            var context = new TracingContext(traceHandler, repeatedCommandThreshold: 1, stopwatchFactory: () => stopwatch = new TestStopwatch());
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT A FROM T";
            ((TestCommand)((TracingCommand)command).GetInnerCommand()).ExecuteAction = () =>
            {
                events.Add("Execute");
                stopwatch!.Advance(TimeSpan.FromSeconds(2));
            };

            command.ExecuteScalar();

            Assert.Equal(new[] { "Executing", "Detected", "Execute", "Executed" }, events);
            Assert.Equal(TimeSpan.FromSeconds(2), executionInfo?.Duration);
        }

        [Fact]
        public void HandlerExceptionPreventsExecution()
        {
            var exception = new InvalidOperationException();
            var context = new TracingContext(CreateTraceHandler((_) => throw exception), repeatedCommandThreshold: 1);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT A FROM T";
            bool executed = false;
            ((TestCommand)((TracingCommand)command).GetInnerCommand()).ExecuteAction = () => executed = true;

            Assert.Same(exception, Assert.Throws<InvalidOperationException>(() => command.ExecuteScalar()));
            Assert.False(executed);
        }

        [Fact]
#if !NET35
        public async Task AsyncQueriesAreCounted()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT A FROM T";

            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
            Assert.Empty(detected);

            using (var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken))
            {
            }
            Assert.Single(detected);
        }
#else
        public void AsyncQueriesAreCounted() { }
#endif

        [Fact]
        public void CounterDoesNotAddShapesBeyondCapacity()
        {
            // 上限は 10,000 件で、すぐに埋まるため定数のまま確認する。
            var counter = new RepeatedCommandCounter();
            int count;
            for (int i = 0; i < RepeatedCommandCounter.Capacity; i++)
            {
                // 上限ちょうどまで数えることを確かめるため、最後の形まで回数を確認する。
                Assert.False(counter.Increment($"SELECT {i} FROM T", 2, () => "", out count, out _));
                Assert.Equal(1, count);
            }

            // 上限に達した後の新しい形は数えない。
            Assert.False(counter.Increment("SELECT A FROM T", 2, () => "", out count, out _));
            Assert.Equal(0, count);
            Assert.False(counter.Increment("SELECT A FROM T", 2, () => "", out count, out _));
            Assert.Equal(0, count);

            // 数えている形は引き続き数えて通知する。
            Assert.True(counter.Increment("SELECT 0 FROM T", 2, () => "", out count, out _));
            Assert.Equal(2, count);
        }

        // ---- 値の組み合わせの数 ----

        [Fact]
        public void DistinctParameterCountEqualsExecutionCountWhenAllValuesDiffer()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 1);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 2);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 3);
            var details = Assert.Single(detected);
            Assert.Equal(3, details.ExecutionCount);
            Assert.Equal(3, details.DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountIsOneForSameValues()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 1);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 1);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 1);
            var details = Assert.Single(detected);
            Assert.Equal(3, details.ExecutionCount);
            Assert.Equal(1, details.DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountIsOneWithoutValues()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T");
            ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Equal(1, Assert.Single(detected).DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountCountsMixedValues()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 4);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 1);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 1);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 2);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 2);
            var details = Assert.Single(detected);
            Assert.Equal(4, details.ExecutionCount);
            Assert.Equal(2, details.DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountCountsLiterals()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = 1");
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = 2");
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = 1");
            Assert.Equal(2, Assert.Single(detected).DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountDistinguishesInListLengths()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            // 要素数の違う IN リストは同じ形に畳まれるが、値の組み合わせは別に数える。
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id IN (1, 2)");
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id IN (1, 2, 3)");
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id IN (1, 2)");
            var details = Assert.Single(detected);
            Assert.Equal(3, details.ExecutionCount);
            Assert.Equal(2, details.DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountSeparatesValues()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            // 値をつなげると同じ文字列になる組み合わせも区別する。
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = @p0 AND Y = @p1", 1, 23);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = @p0 AND Y = @p1", 12, 3);
            Assert.Equal(2, Assert.Single(detected).DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountSeparatesLiteralsAndParameters()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = 1 AND Y = @p0", 23);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = 12 AND Y = @p0", 3);
            Assert.Equal(2, Assert.Single(detected).DistinctParameterCount);

            // IN リストはリテラルとパラメーターのどちらも同じ形に畳むため、リテラルとパラメーターの境目が違っても区別する。
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = 1 AND Y IN (2, @p0)", 3);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = 1 AND Y IN (@p0, @p1)", 2, 3);
            Assert.Equal(2, detected.Count);
            Assert.Equal(2, detected[1].DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountIgnoresOutputParameters()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            for (int i = 0; i < 2; i++)
            {
                ExecuteScalar(connection, "SELECT @o = A FROM T WHERE Id = @p0", command =>
                {
                    AddParameter(command, "@p0", 1);
                    AddParameter(command, "@o", i, direction: ParameterDirection.Output);
                    AddParameter(command, "@r", i, direction: ParameterDirection.ReturnValue);
                });
            }
            Assert.Equal(1, Assert.Single(detected).DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountCountsInputOutputParameters()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            for (int i = 0; i < 2; i++)
                ExecuteScalar(connection, "SELECT @p0 = A FROM T WHERE Id = @p0", command => AddParameter(command, "@p0", i, direction: ParameterDirection.InputOutput));
            Assert.Equal(2, Assert.Single(detected).DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountUsesRawValueOfSensitiveParameter()
        {
            var detected = new List<RepeatedCommandDetails>();
            var masking = new SensitiveParameterMasking(SensitiveParameterMasking.DefaultKeywords, true);
            var context = new TracingContext(CreateTraceHandler(detected.Add), sensitiveParameterMasking: masking, repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            // マスキングは表示のためのもので、数えるときは元の値を使う。
            ExecuteScalar(connection, "SELECT A FROM T WHERE Password = @Password", command => AddParameter(command, "@Password", "a"));
            ExecuteScalar(connection, "SELECT A FROM T WHERE Password = @Password", command => AddParameter(command, "@Password", "b"));
            Assert.Equal(2, Assert.Single(detected).DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountCountsStoredProcedureParameters()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "GetItem", command => AddParameter(command, "@Id", 1), CommandType.StoredProcedure);
            ExecuteScalar(connection, "GetItem", command => AddParameter(command, "@Id", 2), CommandType.StoredProcedure);
            ExecuteScalar(connection, "GetItem", command => AddParameter(command, "@Id", 2), CommandType.StoredProcedure);
            var details = Assert.Single(detected);
            Assert.Equal(3, details.ExecutionCount);
            Assert.Equal(2, details.DistinctParameterCount);
        }

        [Fact]
        public void CounterReleasesValueKeysAfterNotification()
        {
            var counter = new RepeatedCommandCounter();
            int valueKeyCount = 0;
            string GetValueKey() => (++valueKeyCount).ToString(CultureInfo.InvariantCulture);

            Assert.False(counter.Increment("SELECT A FROM T", 2, GetValueKey, out _, out int distinctCount));
            Assert.Equal(0, distinctCount);
            Assert.True(counter.Increment("SELECT A FROM T", 2, GetValueKey, out _, out distinctCount));
            Assert.Equal(2, distinctCount);

            var entries = counter.GetPrivateFieldValue<IDictionary>("_entries");
            Assert.NotNull(entries);
            object? entry = entries!["SELECT A FROM T"];
            Assert.NotNull(entry);
            Assert.Null(entry.GetType().GetProperty("ValueKeys", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(entry, null));

            // 通知後は数えるだけで、値のキーを作らない。
            Assert.False(counter.Increment("SELECT A FROM T", 2, GetValueKey, out int count, out distinctCount));
            Assert.Equal(3, count);
            Assert.Equal(0, distinctCount);
            Assert.Equal(2, valueKeyCount);
        }

        [Fact]
        public void CounterDoesNotCreateValueKeyBeyondCapacity()
        {
            var counter = new RepeatedCommandCounter();
            for (int i = 0; i < RepeatedCommandCounter.Capacity; i++)
                counter.Increment($"SELECT {i} FROM T", 2, () => "", out _, out _);

            int valueKeyCount = 0;
            Assert.False(counter.Increment("SELECT A FROM T", 2, () => (++valueKeyCount).ToString(CultureInfo.InvariantCulture), out int count, out int distinctCount));
            Assert.Equal(0, count);
            Assert.Equal(0, distinctCount);
            Assert.Equal(0, valueKeyCount);
        }

        [Fact]
        public void CounterNotifiesOnceWhenValueKeyReentersCounter()
        {
            var counter = new RepeatedCommandCounter();
            int notificationCount = 0;

            // 値のキーを作る間に、同じ形を数えた場合 (書式化で利用者のコードが同じスコープのクエリを実行した場合など)。
            bool outerNotified = counter.Increment("SELECT A FROM T", 1, () =>
            {
                if (counter.Increment("SELECT A FROM T", 1, () => "inner", out int innerCount, out int innerDistinctCount))
                {
                    notificationCount++;
                    Assert.True(innerDistinctCount <= innerCount);
                }
                return "outer";
            }, out int count, out int distinctCount);
            if (outerNotified)
            {
                notificationCount++;
                Assert.True(distinctCount <= count);
            }

            Assert.Equal(1, notificationCount);
        }

        [Fact]
        public void CounterDoesNotAddShapeWhenCapacityIsReachedWhileCreatingValueKey()
        {
            var counter = new RepeatedCommandCounter();
            for (int i = 0; i < RepeatedCommandCounter.Capacity - 1; i++)
                counter.Increment($"SELECT {i} FROM T", 2, () => "", out _, out _);

            // 値のキーを作る間に、別の形が最後の空きを使った場合は、改めて確認して数えない。
            Assert.False(counter.Increment("SELECT A FROM T", 1, () =>
            {
                counter.Increment("SELECT B FROM T", 2, () => "", out _, out _);
                return "";
            }, out int count, out int distinctCount));
            Assert.Equal(0, count);
            Assert.Equal(0, distinctCount);
        }

        [Fact]
        public void DistinctParameterCountCountsValueThatFailsToFormatAsOneCombination()
        {
            // マスキングされるパラメーター (展開では書式化しない) と、されないパラメーターの両方を確かめる。
            foreach (var name in new[] { "@Password", "@p0" })
            {
                var detected = new List<RepeatedCommandDetails>();
                var masking = new SensitiveParameterMasking(SensitiveParameterMasking.DefaultKeywords, true);
                var context = new TracingContext(CreateTraceHandler(detected.Add), sensitiveParameterMasking: masking, repeatedCommandThreshold: 4);
                using var innerConnection = new TestConnection();
                using var connection = CreateConnection(innerConnection, context);

                // 値の書式化で例外が発生しても、クエリは実行され、数え続ける。
                string commandText = $"SELECT A FROM T WHERE X = {name}";
                ExecuteScalar(connection, commandText, command => AddParameter(command, name, new FormatFailingValue(), DbType.Object));
                ExecuteScalar(connection, commandText, command => AddParameter(command, name, new FormatFailingValue(), DbType.Object));
                ExecuteScalar(connection, commandText, command => AddParameter(command, name, 1, DbType.Int32));
                Assert.Empty(detected);

                ExecuteScalar(connection, commandText, command => AddParameter(command, name, new FormatFailingValue(), DbType.Object));
                var details = Assert.Single(detected);
                Assert.Equal(4, details.ExecutionCount);
                Assert.Equal(2, details.DistinctParameterCount);
            }
        }

        private sealed class FormatFailingValue
        {
            public override string ToString() => throw new InvalidOperationException();
        }

        [Fact]
        public void DistinctParameterCountIsNotConfusedByEmbeddedSeparators()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            // Object の文字列は引用符で囲まずに書式化されるため、値に含まれる文字が値の区切りと紛れないことを確かめる。
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = @p0 AND Y = @p1", command =>
            {
                AddParameter(command, "@p0", "a\0b", DbType.Object);
                AddParameter(command, "@p1", "c", DbType.Object);
            });
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = @p0 AND Y = @p1", command =>
            {
                AddParameter(command, "@p0", "a", DbType.Object);
                AddParameter(command, "@p1", "b\0c", DbType.Object);
            });
            Assert.Equal(2, Assert.Single(detected).DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountTreatsNullAndDBNullAsSameValue()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T WHERE X = @p0", command => AddParameter(command, "@p0", null, DbType.Int32));
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = @p0", command => AddParameter(command, "@p0", DBNull.Value, DbType.Int32));
            Assert.Equal(1, Assert.Single(detected).DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountComparesArrayElements()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T WHERE X = ANY(@p0)", command => AddParameter(command, "@p0", new[] { 1, 2 }, DbType.Object));
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = ANY(@p0)", command => AddParameter(command, "@p0", new[] { 1, 2 }, DbType.Object));
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = ANY(@p0)", command => AddParameter(command, "@p0", new[] { 2, 1 }, DbType.Object));
            Assert.Equal(2, Assert.Single(detected).DistinctParameterCount);
        }

        [Fact]
        public void DistinctParameterCountComparesOnlyBinaryPrefix()
        {
            var detected = new List<RepeatedCommandDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedCommandThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            // バイナリは先頭 32 バイトと長さで書式化するため、それより後ろだけが違う値は同じとして数える (許容している制限)。
            var bytes1 = new byte[40];
            var bytes2 = new byte[40];
            bytes2[35] = 1;
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = @p0", command => AddParameter(command, "@p0", bytes1, DbType.Binary));
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = @p0", command => AddParameter(command, "@p0", bytes2, DbType.Binary));
            Assert.Equal(1, Assert.Single(detected).DistinctParameterCount);
        }
    }
}
