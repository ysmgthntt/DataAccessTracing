using System.Data;
using System.Data.Common;
using Dapper;
using DataAccessTracing.Tests.Mocks;
using MySqlConnector;
using Testcontainers.MySql;

namespace DataAccessTracing.Tests
{
    public class MySqlFixture : IAsyncLifetime
    {
        private readonly MySqlContainer _mySqlContainer = new MySqlBuilder("mysql:8.4")
            .WithDatabase("testdb")
            .WithUsername("testuser")
            .WithPassword("testpwd")
            .Build();

        public async ValueTask InitializeAsync()
        {
            await _mySqlContainer.StartAsync();

            using var connection = new MySqlConnection(_mySqlContainer.GetConnectionString());
            await connection.OpenAsync();

            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE TestTable (Id INT PRIMARY KEY, Value VARCHAR(10) NOT NULL); INSERT INTO TestTable (Id, Value) VALUES "
                + string.Join(", ", Enumerable.Range(1, 100).Select(i => $"({i}, 'Val{i}')"));
            await command.ExecuteNonQueryAsync();
        }

        public ValueTask DisposeAsync()
        {
            return _mySqlContainer.DisposeAsync();
        }

        public string ConnectionString => _mySqlContainer.GetConnectionString();
    }

    public class MySqlTest(MySqlFixture fixture) : IClassFixture<MySqlFixture>
    {
        private string ConnectionString { get; } = fixture.ConnectionString;

        // CommandBehavior.CloseConnection のリーダーを破棄すると接続も閉じられ、接続とリーダーがそれぞれ 1 回ずつ通知されることを、並列に実行して確認する。
        [Fact]
        public async Task DataReaderDispose()
        {
            const int TaskCount = 10;
            const int IterationCount = 20;
            int openCount = 0, closeCount = 0, dataReaderClosedCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = _ => Interlocked.Increment(ref openCount),
                ConnectionClosed = _ => Interlocked.Increment(ref closeCount),
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                DataReaderClosed = info =>
                {
                    Assert.Equal(100, info.RowCount);
                    Interlocked.Increment(ref dataReaderClosedCount);
                },
            };
            var factory = new TracingProviderFactory(MySqlConnectorFactory.Instance, traceHandler);

            void DoWork()
            {
                for (int i = 0; i < IterationCount; i++)
                {
                    using DbConnection connection = factory.CreateConnection()!;
                    connection.ConnectionString = ConnectionString;
                    connection.Open();
                    using DbCommand command = connection.CreateCommand();
                    command.CommandText = "SELECT Id, Value FROM TestTable";
                    using (DbDataReader reader = command.ExecuteReader(CommandBehavior.CloseConnection))
                    {
                        while (reader.Read())
                            Assert.Equal($"Val{reader.GetInt32(0)}", reader.GetString(1));
                    }
                    Assert.Equal(ConnectionState.Closed, connection.State);
                }
            }

            await Task.WhenAll(Enumerable.Range(0, TaskCount).Select(_ => Task.Run(DoWork, TestContext.Current.CancellationToken)));

            Assert.Equal(TaskCount * IterationCount, openCount);
            Assert.Equal(TaskCount * IterationCount, closeCount);
            Assert.Equal(TaskCount * IterationCount, dataReaderClosedCount);
        }

        [Fact]
        public void ConnectionInfoHasDataSourceAndDatabase()
        {
            var opened = new List<(string? DataSource, string? Database)>();
            var closed = new List<(string? DataSource, string? Database)>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = info => opened.Add((info.DataSource, info.Database)),
                ConnectionClosed = info => closed.Add((info.DataSource, info.Database)),
            };

            using DbConnection connection = new TracingProviderFactory(MySqlConnectorFactory.Instance, traceHandler).CreateConnection()!;
            connection.ConnectionString = ConnectionString;
            connection.Open();
            connection.Close();

            string server = new MySqlConnectionStringBuilder(ConnectionString).Server;
            Assert.Equal((server, "testdb"), Assert.Single(opened));
            Assert.Equal((server, "testdb"), Assert.Single(closed));
        }

        // MySqlConnector は SQL 中のパラメーター名を大文字と小文字を区別せずにパラメーターと対応付ける。
        // パラメーターを渡した実行が成功することでその挙動を確認し、既定の Named の展開結果がそれと一致することを確認する。
        [Fact]
        public void NamedExpansionMatchesCaseInsensitiveParameterNames()
        {
            var expanded = TestHelper.AssertExpandedCommandTextReturnsSameRow(MySqlConnectorFactory.Instance, ConnectionString,
                "SELECT Id, @name AS Name, @Name AS Name2 FROM TestTable WHERE Id = @ID",
                command =>
                {
                    TestHelper.AddParameter(command, "@id", DbType.Int32, 5);
                    TestHelper.AddParameter(command, "@NAME", DbType.String, "a'b");
                });
            Assert.Equal("SELECT Id, 'a''b' AS Name, 'a''b' AS Name2 FROM TestTable WHERE Id = 5", expanded);
        }

        // MySqlConnector は、名前のないパラメーターを ? に出てくる順に割り当てる。 Positional の展開結果がそれと一致することを確認する。
        [Fact]
        public void PositionalExpansionMatchesParameterOrder()
        {
            var (row, expanded) = TestHelper.QueryWithExpandedCommandText(MySqlConnectorFactory.Instance, ConnectionString, ParameterBindingMode.Positional,
                connection =>
                {
                    using DbCommand command = connection.CreateCommand();
                    command.CommandText = "SELECT ? AS A, Value FROM TestTable WHERE Id = ?";
                    TestHelper.AddParameter(command, "", DbType.String, "a");
                    TestHelper.AddParameter(command, "", DbType.Int32, 5);
                    using DbDataReader reader = command.ExecuteReader();
                    Assert.True(reader.Read());
                    return (A: reader.GetString(0), Value: reader.GetString(1));
                });
            Assert.Equal(("a", "Val5"), row);
            Assert.Equal("SELECT 'a' AS A, Value FROM TestTable WHERE Id = 5", expanded);
        }

        // MySqlConnector は、 Prepare しなければパラメーターの値を SQL に埋め込んで送るため、 ORDER BY の単独の整数のパラメーターが列の位置として働く。
        // Prepare すると値は定数として扱われ、並べ替えに影響しないため、 2 つ目の Id DESC の順になる。
        // どの順で並んだかを区別できるよう、 Id 順、 Value 順、 Id の降順がすべて違う行を使う。
        [Fact]
        public void IntegerParameterInOrderByIsColumnPositionOnlyWithoutPrepare()
        {
            Assert.Equal(new[] { 2, 3, 10 }, GetIds(position: 1, prepare: false));
            Assert.Equal(new[] { 10, 2, 3 }, GetIds(position: 2, prepare: false));
            Assert.Equal(new[] { 10, 3, 2 }, GetIds(position: 1, prepare: true));
            Assert.Equal(new[] { 10, 3, 2 }, GetIds(position: 2, prepare: true));

            int[] GetIds(int position, bool prepare)
            {
                var traceHandler = new TestTraceHandler
                {
                    ConnectionOpened = _ => { },
                    ConnectionClosed = _ => { },
                    CommandExecuting = _ => { },
                    CommandExecuted = _ => { },
                    DataReaderClosed = _ => { },
                };
                using DbConnection connection = new TracingProviderFactory(MySqlConnectorFactory.Instance, traceHandler).CreateConnection()!;
                connection.ConnectionString = ConnectionString;
                connection.Open();
                using DbCommand command = connection.CreateCommand();
                command.CommandText = "SELECT Id, Value FROM TestTable WHERE Id IN (2, 3, 10) ORDER BY @position, Id DESC";
                TestHelper.AddParameter(command, "@position", DbType.Int32, position);
                if (prepare)
                    command.Prepare();
                using DbDataReader reader = command.ExecuteReader();
                var ids = new List<int>();
                while (reader.Read())
                    ids.Add(reader.GetInt32(0));
                return ids.ToArray();
            }
        }

        // Dapper はパラメーター名を記号なし (a, b) で登録するが、Named の展開は @a に記号ごと一致し、別名の A には一致しない。
        // 匿名型のプロパティは SQL 中の出現順と逆に宣言し、名前でバインドされていることも確認する。
        [Fact]
        public void DapperParametersWithoutPrefixAreExpanded()
        {
            var (row, expanded) = TestHelper.QueryWithExpandedCommandText(MySqlConnectorFactory.Instance, ConnectionString, ParameterBindingMode.Named,
                connection => connection.QuerySingle<DapperRow>("SELECT @a AS A, @b AS B", new { b = "B", a = "A" }));
            Assert.Equal("A", row.A);
            Assert.Equal("B", row.B);
            Assert.Equal("SELECT 'A' AS A, 'B' AS B", expanded);
        }

        // Dapper はリストのパラメーター (IN @ids) を、要素ごとのパラメーターに置き換えてコマンドテキストを書き換える。
        [Fact]
        public void DapperListParametersAreExpanded()
        {
            var (count, expanded) = TestHelper.QueryWithExpandedCommandText(MySqlConnectorFactory.Instance, ConnectionString, ParameterBindingMode.Named,
                connection => connection.ExecuteScalar<int>("SELECT COUNT(*) FROM TestTable WHERE Id IN @ids",
                    new { ids = new[] { 1, 3 } }));
            Assert.Equal(2, count);
            Assert.Equal("SELECT COUNT(*) FROM TestTable WHERE Id IN (1,3)", expanded);
        }

        private sealed class DapperRow
        {
            public string? A { get; set; }

            public string? B { get; set; }
        }

        [Fact]
        public void CommandBuilderTracesAutomaticDataTableUpdates()
        {
            TestHelper.VerifyAutomaticUpdatesAreTraced(MySqlConnectorFactory.Instance, ConnectionString, "CommandBuilderDataTableRows", useDataSet: false);
        }

        [Fact]
        public void CommandBuilderTracesAutomaticDataSetUpdates()
        {
            TestHelper.VerifyAutomaticUpdatesAreTraced(MySqlConnectorFactory.Instance, ConnectionString, "CommandBuilderDataSetRows", useDataSet: true);
        }

#if LIBRARY_NET
        [Fact]
        public async Task DataSourceTracesConnectionsAndCommands()
        {
            int openCount = 0, closeCount = 0, dataReaderClosedCount = 0;
            var executing = new List<string>();
            var executed = new List<string>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = _ => openCount++,
                ConnectionClosed = _ => closeCount++,
                CommandExecuting = info => executing.Add(info.CommandText),
                CommandExecuted = info => executed.Add(info.CommandText),
                DataReaderClosed = _ => dataReaderClosedCount++,
            };
            await using DbDataSource dataSource = new TracingProviderFactory(MySqlConnectorFactory.Instance, traceHandler).CreateDataSource(ConnectionString);

            await using (await dataSource.OpenConnectionAsync(TestContext.Current.CancellationToken))
            {
                Assert.Equal(1, openCount);
                Assert.Equal(0, closeCount);
            }
            Assert.Equal(1, closeCount);

            const string CommandText = "SELECT Value FROM TestTable WHERE Id = 1";
            await using DbCommand command = dataSource.CreateCommand(CommandText);
            Assert.Equal("Val1", await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
            await using (DbDataReader reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken))
            {
                Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
                Assert.Equal("Val1", reader.GetString(0));
            }
            Assert.Equal(1, dataReaderClosedCount);
            Assert.Equal(new[] { CommandText, CommandText }, executing);
            Assert.Equal(executing, executed);
        }
#endif
    }
}
