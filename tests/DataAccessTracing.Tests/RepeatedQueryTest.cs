using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    // DataAccessTraceScope.Resolver はグローバルな設定のため、このテストでは設定せず、Begin だけを使う。
    public partial class RepeatedQueryTest
    {
        private static TestTraceHandler CreateTraceHandler(Action<RepeatedQueryDetails> detected)
            => new()
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                DataReaderClosed = (_) => { },
                RepeatedQueryDetected = detected,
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
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 3);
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
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T");
            connection.Close();
            Assert.Null(connection.Info.GetPrivateFieldValue<object>("_repeatedQueryCounter"));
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
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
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
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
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
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = 1");
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = 2");
            Assert.Empty(detected);

            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = 3");
            var details = Assert.Single(detected);
            Assert.Equal(3, details.ExecutionCount);
            Assert.Equal("SELECT A FROM T WHERE Id = 3", details.ExecutionInfo.CommandText);
            Assert.Equal("SELECT A FROM T WHERE Id = ?", details.CommandShape);
        }

        [Fact]
        public void NonTextCommandsAreCountedByCommandText()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            // ストアドプロシージャ名などは SQL ではないため、リテラルを置き換えずにそのまま比べる。
            ExecuteScalar(connection, "GetItem 1", CommandType.StoredProcedure);
            ExecuteScalar(connection, "GetItem 2", CommandType.StoredProcedure);
            Assert.Empty(detected);

            ExecuteScalar(connection, "GetItem 2", CommandType.StoredProcedure);
            var details = Assert.Single(detected);
            Assert.Equal("GetItem 2", details.ExecutionInfo.CommandText);
            Assert.Equal("GetItem 2", details.CommandShape);
        }

        [Fact]
        public void ReaderAndScalarAreCountedTogether()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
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
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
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
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 1);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            using var scope = DataAccessTraceScope.Begin();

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
            using var scope = DataAccessTraceScope.Begin();

            ExecuteScalar(connection, "SELECT A FROM T");
            ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Null(connection.Info.GetPrivateFieldValue<object>("_repeatedQueryCounter"));
            Assert.Null(scope.GetPrivateFieldValue<object>("_repeatedQueryCounter"));
        }

        [Fact]
        public void FillOnOpenConnectionIsCounted()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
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
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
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
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            int readerCount = 0;
            using var command = CreateReturningInsertCommand(connection, () => readerCount++);
            using var innerAdapter = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(innerAdapter, context) { InsertCommand = command };
            using var table = CreateTableWithAddedRows(2);

            using var scope = DataAccessTraceScope.Begin();
            adapter.Update(table);
            Assert.Equal(2, readerCount);
            Assert.Empty(detected);

            // Update の後の通常の ExecuteReader は、 Update の分を含めずに数える。
            AssertReaderIsCountedAfterUpdate(command, detected);
        }

        [Fact]
        public void DataAdapterUpdateWithoutRowEventsIsNotCounted()
            => AssertUpdateWithoutRowEventsIsNotCounted((adapter, table) => adapter.Update(table));

        [Fact]
        public void DataAdapterUpdateDataSetWithoutRowEventsIsNotCounted()
            => AssertUpdateWithoutRowEventsIsNotCounted((adapter, table) =>
            {
                table.TableName = "Table";
                using var dataSet = new DataSet();
                dataSet.Tables.Add(table);
                adapter.Update(dataSet);
            });

        private static void AssertUpdateWithoutRowEventsIsNotCounted(Action<TracingDataAdapter, DataTable> update)
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            int readerCount = 0;
            using var command = CreateReturningInsertCommand(connection, () => readerCount++);
            // イベントがないアダプターでは、ラッパーのコマンドの ExecuteReader が呼ばれる。
            using var innerAdapter = new TestDataAdapterWithoutRowEvents();
            using var adapter = new TracingDataAdapter(innerAdapter, context) { InsertCommand = command };
            using var table = CreateTableWithAddedRows(2);

            using var scope = DataAccessTraceScope.Begin();
            update(adapter, table);
            Assert.Equal(2, readerCount);
            Assert.Empty(detected);

            AssertReaderIsCountedAfterUpdate(command, detected);
        }

        [Fact]
        public void DataAdapterUpdateWithCommandReplacedInRowUpdatingIsNotCounted()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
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

            using var scope = DataAccessTraceScope.Begin();
            adapter.Update(table);
            Assert.Equal(2, readerCount);
            Assert.Empty(detected);
        }

        [Fact]
        public void CommandRemovedFromAdapterDuringUpdateIsCountedAfterUpdate()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            using var command = CreateReturningInsertCommand(connection, () => { });
            using var innerAdapter = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(innerAdapter, context) { InsertCommand = command };
            // Update の途中でアダプターからコマンドを外しても、 Update の後はコマンドに印が残らない。
            adapter.RowUpdated += (_, _) => adapter.InsertCommand = null;
            using var table = CreateTableWithAddedRows(1);

            using var scope = DataAccessTraceScope.Begin();
            adapter.Update(table);
            Assert.Null(adapter.InsertCommand);
            Assert.Empty(detected);

            AssertReaderIsCountedAfterUpdate(command, detected);
        }

        [Fact]
        public void ReaderExecutedByRowUpdatedHandlerIsCounted()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            using var command = CreateReturningInsertCommand(connection, () => { });
            using var query = connection.CreateCommand();
            query.CommandText = "SELECT B FROM U";
            using var innerAdapter = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(innerAdapter, context) { InsertCommand = command };
            // Update が実行するコマンドは数えないが、利用者がハンドラーで行ごとに実行するクエリは、 N+1 問題になるため数える。
            adapter.RowUpdated += (_, _) => query.ExecuteReader().Dispose();
            using var table = CreateTableWithAddedRows(2);

            using var scope = DataAccessTraceScope.Begin();
            adapter.Update(table);
            Assert.Equal("SELECT B FROM U", Assert.Single(detected).ExecutionInfo.CommandText);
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
        private static void AssertReaderIsCountedAfterUpdate(DbCommand command, List<RepeatedQueryDetails> detected)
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
                RepeatedQueryDetected = (_) =>
                {
                    events.Add("Detected");
                    // ハンドラーの処理時間は実行時間に含めない。
                    stopwatch!.Advance(TimeSpan.FromSeconds(1));
                },
            };
            var context = new TracingContext(traceHandler, repeatedQueryThreshold: 1, stopwatchFactory: () => stopwatch = new TestStopwatch());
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
            var context = new TracingContext(CreateTraceHandler((_) => throw exception), repeatedQueryThreshold: 1);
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
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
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
    }
}
