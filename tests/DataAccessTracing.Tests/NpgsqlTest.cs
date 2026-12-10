using System.Data;
using Dapper;
using DataAccessTracing.Tests.Mocks;
using Npgsql;
using Testcontainers.PostgreSql;

namespace DataAccessTracing.Tests
{
    public class NpgsqlFixture : IAsyncLifetime
    {
        private readonly PostgreSqlContainer _postgresContainer = new PostgreSqlBuilder("postgres:17-alpine")
            .WithDatabase("testdb")
            .WithUsername("testuser")
            .WithPassword("testpwd")
            .Build();

        public async ValueTask InitializeAsync()
        {
            await _postgresContainer.StartAsync();

            using var connection = new NpgsqlConnection(_postgresContainer.GetConnectionString());
            await connection.OpenAsync();

            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE TestTable (Id NUMERIC PRIMARY KEY, Value VARCHAR(10) NOT NULL);";
            await command.ExecuteNonQueryAsync();
            for (int i = 1; i <= 100; i++)
            {
                command.CommandText = $"INSERT INTO TestTable (Id, Value) VALUES ({i}, 'Val{i}')";
                await command.ExecuteNonQueryAsync();
            }
        }

        public ValueTask DisposeAsync()
        {
            return _postgresContainer.DisposeAsync();
        }

        public string ConnectionString => _postgresContainer.GetConnectionString();
    }

    public class NpgsqlTest(NpgsqlFixture fixture) : IClassFixture<NpgsqlFixture>
    {
        private string ConnectionString { get; } = fixture.ConnectionString;

        [Fact]
        public async Task DataReaderDispose()
        {
            void DoWork()
            {
                var traceHandler = new TestTraceHandler
                {
                    ConnectionOpened = (_) => { },
                    ConnectionClosed = (_) => { },
                    CommandExecuting = (_) => { },
                    CommandExecuted = (_) => { },
                    DataReaderClosed = (_) => { },
                };
                var factory = new TracingProviderFactory(NpgsqlFactory.Instance, traceHandler);
                for (int i = 0; i < 500; i++)
                {
                    var connection = factory.CreateConnection()!;
                    connection.ConnectionString = ConnectionString;
                    connection.Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "SELECT * FROM TestTable";
                    using var dr = command.ExecuteReader(CommandBehavior.CloseConnection);
                    decimal id;
                    string? val;
                    while (dr.Read())
                    {
                        id = Convert.ToDecimal(dr["Id"]);
                        val = dr["Value"]?.ToString();
                    }
                }
            }

            Task[] tasks = new Task[50];
            for (int i = 0; i < tasks.Length; i++)
                tasks[i] = Task.Run(DoWork, TestContext.Current.CancellationToken);

            await Task.WhenAll(tasks);
        }

        // Npgsql は SQL 中のパラメーター名を大文字と小文字を区別せずにパラメーターと対応付ける。
        // パラメーターを渡した実行が成功することでその挙動を確認し、既定の Named の展開結果がそれと一致することを確認する。
        [Fact]
        public void NamedExpansionMatchesCaseInsensitiveParameterNames()
        {
            var expanded = TestHelper.AssertExpandedCommandTextReturnsSameRow(NpgsqlFactory.Instance, ConnectionString,
                "SELECT @ID AS Id, @name AS Name, @Name AS Name2",
                command =>
                {
                    TestHelper.AddParameter(command, "@id", DbType.Int32, 5);
                    TestHelper.AddParameter(command, "@NAME", DbType.String, "a");
                });
            Assert.Equal("SELECT 5 AS Id, 'a' AS Name, 'a' AS Name2", expanded);
        }

        // Dapper はパラメーター名を記号なし (a, b) で登録するが、Named の展開は @a に記号ごと一致し、別名の A には一致しない。
        // 匿名型のプロパティは SQL 中の出現順と逆に宣言し、名前でバインドされていることも確認する。
        [Fact]
        public void DapperParametersWithoutPrefixAreExpanded()
        {
            var (row, expanded) = TestHelper.QueryWithExpandedCommandText(NpgsqlFactory.Instance, ConnectionString, ParameterBindingMode.Named,
                connection => connection.QuerySingle<DapperRow>("SELECT @a AS A, @b AS B", new { b = "B", a = "A" }));
            Assert.Equal("A", row.A);
            Assert.Equal("B", row.B);
            Assert.Equal("SELECT 'A' AS A, 'B' AS B", expanded);
        }

        // Dapper はリストのパラメーター (IN @ids) を、要素ごとのパラメーターに置き換えてコマンドテキストを書き換える。
        [Fact]
        public void DapperListParametersAreExpanded()
        {
            var (count, expanded) = TestHelper.QueryWithExpandedCommandText(NpgsqlFactory.Instance, ConnectionString, ParameterBindingMode.Named,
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

#if NET
        [Fact]
        public async Task DataReaderDisposeAsync()
        {
            async Task DoWork()
            {
                var traceHandler = new TestTraceHandler
                {
                    ConnectionOpened = (_) => { },
                    ConnectionClosed = (_) => { },
                    CommandExecuting = (_) => { },
                    CommandExecuted = (_) => { },
                    DataReaderClosed = (_) => { },
                };
                var factory = new TracingProviderFactory(NpgsqlFactory.Instance, traceHandler);
                for (int i = 0; i < 500; i++)
                {
                    var connection = factory.CreateConnection()!;
                    connection.ConnectionString = ConnectionString;
                    await connection.OpenAsync(TestContext.Current.CancellationToken);
                    using var command = connection.CreateCommand();
                    command.CommandText = "SELECT * FROM TestTable";
                    await using var dr = await command.ExecuteReaderAsync(CommandBehavior.CloseConnection, TestContext.Current.CancellationToken);
                    decimal id;
                    string? val;
                    while (await dr.ReadAsync(TestContext.Current.CancellationToken))
                    {
                        id = await dr.GetFieldValueAsync<decimal>(dr.GetOrdinal("Id"), TestContext.Current.CancellationToken);
                        val = await dr.GetFieldValueAsync<string>(dr.GetOrdinal("Value"), TestContext.Current.CancellationToken);
                    }
                }
            }

            Task[] tasks = new Task[50];
            for (int i = 0; i < tasks.Length; i++)
                tasks[i] = Task.Run(DoWork, TestContext.Current.CancellationToken);

            await Task.WhenAll(tasks);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task DataSourceTest(bool createUsingFactory)
        {
            int openCount = 0, closeCount = 0, executingCount = 0, executedCount = 0, dataReaderClosedCount = 0;
            string? sql = null;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) =>
                {
                    openCount++;
                },
                ConnectionClosed = (_) =>
                {
                    closeCount++;
                },
                CommandExecuting = (info) =>
                {
                    Assert.Equal(sql, info.CommandText);
                    executingCount++;
                },
                CommandExecuted = (info) =>
                {
                    Assert.Equal(sql, info.CommandText);
                    executedCount++;
                },
                DataReaderClosed = (info) =>
                {
                    Assert.Equal(1, info.RowCount);
                    dataReaderClosedCount++;
                },
            };
            var factory = new TracingProviderFactory(NpgsqlFactory.Instance, traceHandler);
            using var dataSource = createUsingFactory ? factory.CreateDataSource(ConnectionString)
#pragma warning disable CA2000
                : new TracingDataSource(NpgsqlDataSource.Create(ConnectionString), factory);
#pragma warning restore CA2000
            using (var connection = dataSource.CreateConnection())
            {
                Assert.Equal(0, openCount);
                connection.Open();
                Assert.Equal(1, openCount);
                Assert.Equal(0, closeCount);
            }
            Assert.Equal(1, closeCount);
            Assert.Equal(1, openCount);
            using (var connection = dataSource.OpenConnection())
            {
                Assert.Equal(2, openCount);
                Assert.Equal(1, closeCount);
            }
            Assert.Equal(2, closeCount);
            using (var command = dataSource.CreateCommand())
            {
                sql = "SELECT * FROM TestTable WHERE ID = 1";
                command.CommandText = sql;
                Assert.Equal(2, openCount);
                Assert.Equal(2, closeCount);
                Assert.Equal(0, executingCount);
                Assert.Equal(0, executedCount);
                command.ExecuteScalar();
                Assert.Equal(2, openCount);
                Assert.Equal(2, closeCount);
                Assert.Equal(1, executingCount);
                Assert.Equal(1, executedCount);
                command.ExecuteNonQuery();
                Assert.Equal(2, openCount);
                Assert.Equal(2, closeCount);
                Assert.Equal(2, executingCount);
                Assert.Equal(2, executedCount);
                using (var dr = command.ExecuteReader(CommandBehavior.CloseConnection))
                {
                    Assert.Equal(2, openCount);
                    Assert.Equal(2, closeCount);
                    Assert.Equal(3, executingCount);
                    Assert.Equal(3, executedCount);
                    Assert.Equal(0, dataReaderClosedCount);
                    if (dr.Read())
                    {
                        Assert.Equal(1, dr.GetInt32(dr.GetOrdinal("Id")));
                        Assert.Equal("Val1", dr.GetString(dr.GetOrdinal("Value")));
                    }
                }
                Assert.Equal(2, closeCount);
                Assert.Equal(1, dataReaderClosedCount);
            }
            using (var command = dataSource.CreateCommand())
            {
                sql = "SELECT * FROM TestTable WHERE ID = 2";
                command.CommandText = sql;
                Assert.Equal(2, openCount);
                Assert.Equal(2, closeCount);
                Assert.Equal(3, executingCount);
                Assert.Equal(3, executedCount);
                await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
                Assert.Equal(2, openCount);
                Assert.Equal(2, closeCount);
                Assert.Equal(4, executingCount);
                Assert.Equal(4, executedCount);
                await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
                Assert.Equal(2, openCount);
                Assert.Equal(2, closeCount);
                Assert.Equal(5, executingCount);
                Assert.Equal(5, executedCount);
                await using (var dr = await command.ExecuteReaderAsync(CommandBehavior.CloseConnection, TestContext.Current.CancellationToken))
                {
                    Assert.Equal(2, openCount);
                    Assert.Equal(2, closeCount);
                    Assert.Equal(6, executingCount);
                    Assert.Equal(6, executedCount);
                    Assert.Equal(1, dataReaderClosedCount);
                    if (await dr.ReadAsync(TestContext.Current.CancellationToken))
                    {
                        Assert.Equal(2, await dr.GetFieldValueAsync<int>(dr.GetOrdinal("Id"), TestContext.Current.CancellationToken));
                        Assert.Equal("Val2", await dr.GetFieldValueAsync<string>(dr.GetOrdinal("Value"), TestContext.Current.CancellationToken));
                    }
                }
                Assert.Equal(2, closeCount);
                Assert.Equal(2, dataReaderClosedCount);
            }
            Assert.Equal(2, openCount);
            Assert.Equal(2, closeCount);
            Assert.Equal(6, executingCount);
            Assert.Equal(6, executedCount);
            Assert.Equal(2, dataReaderClosedCount);
        }
#endif
    }
}
