using System.Data;
using System.Data.Common;
using Dapper;
using DataAccessTracing.Diagnostics;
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

        // OnConnectionOpened は内部の接続の StateChange の中で通知されるため、その時点で実際の値を取得できることを確認する。
        [Fact]
        public void ConnectionInfoHasDataSourceAndDatabase()
        {
            var opened = new List<(string? DataSource, string? Database)>();
            var closed = new List<(string? DataSource, string? Database)>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => opened.Add((info.DataSource, info.Database)),
                ConnectionClosed = (info) => closed.Add((info.DataSource, info.Database)),
            };

            using DbConnection connection = new TracingProviderFactory(NpgsqlFactory.Instance, traceHandler).CreateConnection()!;
            connection.ConnectionString = ConnectionString;
            connection.Open();
            connection.Close();

            var builder = new NpgsqlConnectionStringBuilder(ConnectionString);
            Assert.Equal(($"tcp://{builder.Host}:{builder.Port}", "testdb"), Assert.Single(opened));
            Assert.Equal(($"tcp://{builder.Host}:{builder.Port}", "testdb"), Assert.Single(closed));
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

        // 配列のパラメーターは PostgreSQL の配列の書き方で展開され、展開後のコマンドテキストを実行しても同じ結果になる。
        // 日時・Guid・時間間隔の配列は型変換を付けて展開され、text[] にならずに列と比較できる。
        // 空やすべての要素が null の配列は、宣言された要素の型で型変換され、比較の相手がない cardinality や array_length でも実行できる。
        // UTC の日時がセッションのタイムゾーンで解釈されないことを確認するため、セッションのタイムゾーンを UTC 以外にする。
        [Fact]
        public void ArrayParametersAreExpandedAsPostgreSqlArrays()
        {
            var expanded = TestHelper.AssertExpandedCommandTextReturnsSameRow(NpgsqlFactory.Instance, ConnectionString + ";Timezone=Asia/Tokyo",
                "SELECT (SELECT COUNT(*) FROM TestTable WHERE Id = ANY(@ids)) AS Count, @names AS Names, "
                    + "(SELECT COUNT(*) FROM TestTable WHERE Id = ANY(@empty)) AS EmptyCount, "
                    + "(SELECT COUNT(*) FROM (VALUES (TIMESTAMP '2024-01-02 03:04:05')) AS v(t) WHERE t = ANY(@dates)) AS DateCount, "
                    + "(SELECT COUNT(*) FROM (VALUES (TIMESTAMPTZ '2024-01-02 03:04:05+00')) AS v(t) WHERE t = ANY(@utcDates)) AS UtcDateCount, "
                    + "(SELECT COUNT(*) FROM (VALUES ('3f2504e0-4f89-11d3-9a0c-0305e82c3301'::uuid)) AS v(u) WHERE u = ANY(@guids)) AS GuidCount, "
                    + "(SELECT COUNT(*) FROM (VALUES ('3f2504e0-4f89-11d3-9a0c-0305e82c3301'::uuid)) AS v(u) WHERE u = ANY(@nullGuids)) AS NullGuidCount, "
                    + "cardinality(@empty) AS EmptyCardinality, array_length(@nullGuids, 1) AS NullGuidLength, "
                    + "@spans AS Spans",
                command =>
                {
                    AddParameter(command, "@ids", new[] { 1, 3 });
                    AddParameter(command, "@names", new List<string> { "a", "b'c" });
                    AddParameter(command, "@empty", new int[0]);
                    AddParameter(command, "@dates", new[] { new DateTime(2024, 1, 2, 3, 4, 5) });
                    AddParameter(command, "@utcDates", new[] { new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc) });
                    AddParameter(command, "@guids", new[] { new Guid("3f2504e0-4f89-11d3-9a0c-0305e82c3301") });
                    AddParameter(command, "@nullGuids", new Guid?[] { null });
                    AddParameter(command, "@spans", new[] { new TimeSpan(1, 2, 3), new TimeSpan(1, 2, 3, 4, 500), -new TimeSpan(1, 2, 3, 4) });
                });
            Assert.Equal("SELECT (SELECT COUNT(*) FROM TestTable WHERE Id = ANY(ARRAY[1, 3])) AS Count, ARRAY['a', 'b''c'] AS Names, "
                + "(SELECT COUNT(*) FROM TestTable WHERE Id = ANY('{}'::integer[])) AS EmptyCount, "
                + "(SELECT COUNT(*) FROM (VALUES (TIMESTAMP '2024-01-02 03:04:05')) AS v(t) WHERE t = ANY(ARRAY['2024-01-02 03:04:05']::timestamp[])) AS DateCount, "
                + "(SELECT COUNT(*) FROM (VALUES (TIMESTAMPTZ '2024-01-02 03:04:05+00')) AS v(t) WHERE t = ANY(ARRAY['2024-01-02 03:04:05+00']::timestamptz[])) AS UtcDateCount, "
                + "(SELECT COUNT(*) FROM (VALUES ('3f2504e0-4f89-11d3-9a0c-0305e82c3301'::uuid)) AS v(u) WHERE u = ANY(ARRAY['3f2504e0-4f89-11d3-9a0c-0305e82c3301']::uuid[])) AS GuidCount, "
                + "(SELECT COUNT(*) FROM (VALUES ('3f2504e0-4f89-11d3-9a0c-0305e82c3301'::uuid)) AS v(u) WHERE u = ANY('{NULL}'::uuid[])) AS NullGuidCount, "
                + "cardinality('{}'::integer[]) AS EmptyCardinality, array_length('{NULL}'::uuid[], 1) AS NullGuidLength, "
                + "ARRAY['01:02:03', '1 02:03:04.5', '-1 -02:03:04']::interval[] AS Spans", expanded);

            // 配列の DbType は設定せず、Npgsql に値の型から推論させる。
            static void AddParameter(DbCommand command, string name, object value)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = name;
                parameter.Value = value;
                command.Parameters.Add(parameter);
            }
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

        // SelectCommand だけを設定したアダプターの Update で自動生成されたコマンドが、行ごとに通知されることを確認する。
        // Fill を実行していないアダプターでも生成できることを確認するため、更新する行は別のアダプターで取得する。
        private void VerifyAutomaticUpdatesAreTraced(bool useDataSet)
        {
            var executing = new List<(Guid Id, string Text, string? Caller)>();
            var executed = new List<(Guid Id, string Text, int RecordsAffected, ConnectionInfo? Connection, TransactionInfo? Transaction)>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info => executing.Add((info.ExecutionId, info.CommandText, info.CallerMethod?.Name)),
                CommandExecuted = info => executed.Add((info.ExecutionId, info.CommandText, info.RecordsAffected, info.ConnectionInfo, info.TransactionInfo)),
                DataReaderClosed = _ => { },
            };
            var factory = new TracingProviderFactory(NpgsqlFactory.Instance, traceHandler);
            using DbConnection connection = factory.CreateConnection()!;
            connection.ConnectionString = ConnectionString;
            connection.Open();
            // Npgsql 8 は一時テーブルの列を読み取り専用と判定し、正しい INSERT を生成できないため、通常のテーブルを使う。
            // テストは並列に実行されるため、テーブル名を分ける。
            string tableName = useDataSet ? "CommandBuilderDataSetRows" : "CommandBuilderDataTableRows";
            using (DbCommand setup = connection.CreateCommand())
            {
                setup.CommandText = $@"
                    CREATE TABLE {tableName} (Id INT PRIMARY KEY, Name VARCHAR(50));
                    INSERT INTO {tableName} (Id, Name)
                    VALUES (1, 'Original 1'), (2, 'Delete 1'), (3, 'Original 2'), (4, 'Delete 2');";
                setup.ExecuteNonQuery();
            }

            using DbCommand select = connection.CreateCommand();
            select.CommandText = $"SELECT Id, Name FROM {tableName} ORDER BY Id";
            using var dataSet = new DataSet();
            DataTable table = dataSet.Tables.Add("Table");
            using (DbDataAdapter fillAdapter = factory.CreateDataAdapter()!)
            {
                fillAdapter.SelectCommand = select;
                Assert.Equal(4, fillAdapter.Fill(table));
            }
            table.Rows[0]["Name"] = "Updated 1";
            table.Rows[1].Delete();
            table.Rows[2]["Name"] = "Updated 2";
            table.Rows[3].Delete();
            table.Rows.Add(5, "Inserted 1");
            table.Rows.Add(6, "Inserted 2");

            using DbDataAdapter adapter = factory.CreateDataAdapter()!;
            adapter.SelectCommand = select;
            using DbCommandBuilder builder = factory.CreateCommandBuilder()!;
            builder.DataAdapter = adapter;
            executing.Clear();
            executed.Clear();
            Assert.Equal(6, useDataSet ? adapter.Update(dataSet) : adapter.Update(table));

            Assert.Equal(new[] { "UPDATE", "DELETE", "UPDATE", "DELETE", "INSERT", "INSERT" }, executing.Select(item => item.Text.Split(' ')[0]));
            Assert.Equal(6, executing.Select(item => item.Id).Distinct().Count());
            // Npgsql のメソッドではなく、 Update の呼び出し元が通知される。
            Assert.All(executing, item => Assert.Equal(nameof(VerifyAutomaticUpdatesAreTraced), item.Caller));
            Assert.Equal(executing.Select(item => (item.Id, item.Text)), executed.Select(item => (item.Id, item.Text)));
            Assert.All(executed, item =>
            {
                Assert.Equal(1, item.RecordsAffected);
                Assert.Same(((TracingConnection)connection).Info, item.Connection);
                Assert.Null(item.Transaction);
            });

            using DbDataReader reader = select.ExecuteReader();
            var rows = new List<(int Id, string Name)>();
            while (reader.Read())
                rows.Add((reader.GetInt32(0), reader.GetString(1)));
            Assert.Equal(new[] { (1, "Updated 1"), (3, "Updated 2"), (5, "Inserted 1"), (6, "Inserted 2") }, rows);
        }

        [Fact]
        public void CommandBuilderTracesAutomaticDataTableUpdates()
        {
            VerifyAutomaticUpdatesAreTraced(useDataSet: false);
        }

        [Fact]
        public void CommandBuilderTracesAutomaticDataSetUpdates()
        {
            VerifyAutomaticUpdatesAreTraced(useDataSet: true);
        }

#if LIBRARY_NET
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
