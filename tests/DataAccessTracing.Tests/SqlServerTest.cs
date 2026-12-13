using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;
#if !NET35
using Dapper;
#endif
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;
#if !NET35
using Microsoft.Data.SqlClient;
#else
using System.Data.SqlClient;
#endif

namespace DataAccessTracing.Tests
{
    public class SqlServerTest
#if !NET35
        (SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
#else
        : IUseFixture<DataAccessTracing.Tests.Net35.SqlServerFixture>
#endif
    {
#if !NET35
        private string ConnectionString { get; } = fixture.ConnectionString;
#else
        private string ConnectionString { get; set; } = "";
        public void SetFixture(DataAccessTracing.Tests.Net35.SqlServerFixture fixture)
        {
            ConnectionString = fixture.ConnectionString;
        }
#endif

        private void RunWithProviders(Action<DbProviderFactory, DbConnection, DbTransaction> test, TestTraceHandler? traceHandler = null)
        {
            DbProviderFactory[] factories =
            [
                SqlClientFactory.Instance,
                traceHandler is null
                    ? new TracingProviderFactory(SqlClientFactory.Instance)
                    : new TracingProviderFactory(SqlClientFactory.Instance, traceHandler),
            ];

            foreach (var factory in factories)
            {
                using var connection = factory.CreateConnection()!;
                connection.ConnectionString = ConnectionString;
                connection.Open();
                using var transaction = connection.BeginTransaction();
                using (var setup = connection.CreateCommand())
                {
                    setup.Transaction = transaction;
                    setup.CommandText = @"
                        CREATE TABLE CommandBuilderTestRows (
                            Id INT NOT NULL PRIMARY KEY,
                            Name NVARCHAR(50) NULL
                        );
                        INSERT INTO CommandBuilderTestRows (Id, Name)
                        VALUES (1, N'Original'), (2, N'Delete');";
                    setup.ExecuteNonQuery();
                }

                test(factory, connection, transaction);
                transaction.Rollback();
            }
        }

        private void UpdateRows(bool assignGeneratedCommands, bool useColumnsForParameterNames, bool useDataSet = false)
        {
            RunWithProviders((factory, connection, transaction) =>
            {
                using var select = factory.CreateCommand()!;
                select.Connection = connection;
                select.Transaction = transaction;
                select.CommandText = "SELECT Id, Name FROM CommandBuilderTestRows ORDER BY Id";
                using var adapter = factory.CreateDataAdapter()!;
                adapter.SelectCommand = select;
                using var builder = factory.CreateCommandBuilder()!;
                builder.DataAdapter = adapter;

                if (assignGeneratedCommands)
                {
                    adapter.InsertCommand = builder.GetInsertCommand(useColumnsForParameterNames);
                    adapter.UpdateCommand = builder.GetUpdateCommand(useColumnsForParameterNames);
                    adapter.DeleteCommand = builder.GetDeleteCommand(useColumnsForParameterNames);
                }

                using var dataSet = new DataSet();
                using var table = new DataTable("Table");
                dataSet.Tables.Add(table);
                Assert.Equal(2, useDataSet ? adapter.Fill(dataSet) : adapter.Fill(table));
                table.Rows[0]["Name"] = "Updated";
                table.Rows[1].Delete();
                table.Rows.Add(3, "Inserted");
                Assert.Equal(3, useDataSet ? adapter.Update(dataSet) : adapter.Update(table));
                Assert.Equal(DataRowState.Unchanged, table.Rows[0].RowState);
                Assert.Equal(DataRowState.Unchanged, table.Rows[1].RowState);

                table.Clear();
                Assert.Equal(2, useDataSet ? adapter.Fill(dataSet) : adapter.Fill(table));
                Assert.Equal(1, table.Rows[0]["Id"]);
                Assert.Equal("Updated", table.Rows[0]["Name"]);
                Assert.Equal(3, table.Rows[1]["Id"]);
                Assert.Equal("Inserted", table.Rows[1]["Name"]);
            });
        }

        [Fact]
        public void CommandBuilderAutomaticallyUpdatesRows()
        {
            UpdateRows(assignGeneratedCommands: false, useColumnsForParameterNames: false);
        }

        [Fact]
        public void CommandBuilderAutomaticallyUpdatesDataSet()
        {
            UpdateRows(assignGeneratedCommands: false, useColumnsForParameterNames: false, useDataSet: true);
        }

        private void VerifyAutomaticCommandsUseTransaction(bool useDataSet)
        {
            DbProviderFactory[] factories =
            [
                SqlClientFactory.Instance,
                new TracingProviderFactory(SqlClientFactory.Instance),
            ];
            foreach (var factory in factories)
            {
                using var connection = factory.CreateConnection()!;
                connection.ConnectionString = ConnectionString;
                connection.Open();
                using (var setup = connection.CreateCommand())
                {
                    setup.CommandText = @"
                        CREATE TABLE #CommandBuilderTransactionRows (
                            Id INT NOT NULL PRIMARY KEY,
                            Name NVARCHAR(50) NOT NULL
                        );
                        INSERT INTO #CommandBuilderTransactionRows (Id, Name)
                        VALUES (1, N'Original'), (2, N'Delete');";
                    setup.ExecuteNonQuery();
                }

                using var transaction = connection.BeginTransaction();
                using var select = connection.CreateCommand();
                select.Transaction = transaction;
                select.CommandText = "SELECT Id, Name FROM #CommandBuilderTransactionRows ORDER BY Id";
                using var adapter = factory.CreateDataAdapter()!;
                adapter.SelectCommand = select;
                using var builder = factory.CreateCommandBuilder()!;
                builder.DataAdapter = adapter;
                using var dataSet = new DataSet();
                var table = dataSet.Tables.Add("Table");
                Assert.Equal(2, useDataSet ? adapter.Fill(dataSet) : adapter.Fill(table));
                table.Rows[0]["Name"] = "Updated";
                table.Rows[1].Delete();
                table.Rows.Add(3, "Inserted");
                Assert.Equal(3, useDataSet ? adapter.Update(dataSet) : adapter.Update(table));

                using var verify = connection.CreateCommand();
                verify.Transaction = transaction;
                verify.CommandText = "SELECT Id, Name FROM #CommandBuilderTransactionRows ORDER BY Id";
                static List<(int Id, string Name)> ReadRows(DbCommand command)
                {
                    using var reader = command.ExecuteReader();
                    var rows = new List<(int Id, string Name)>();
                    while (reader.Read())
                        rows.Add((reader.GetInt32(0), reader.GetString(1)));
                    return rows;
                }
                Assert.Equal(new[] { (1, "Updated"), (3, "Inserted") }, ReadRows(verify));

                transaction.Rollback();
                verify.Transaction = null;
                Assert.Equal(new[] { (1, "Original"), (2, "Delete") }, ReadRows(verify));
            }
        }

        [Fact]
        public void CommandBuilderDataTableUpdatesUseSelectTransaction()
        {
            VerifyAutomaticCommandsUseTransaction(useDataSet: false);
        }

        [Fact]
        public void CommandBuilderDataSetUpdatesUseSelectTransaction()
        {
            VerifyAutomaticCommandsUseTransaction(useDataSet: true);
        }

        [Fact]
        public void CommandBuilderUpdatesDataSetAfterFillingDataTable()
        {
            RunWithProviders((factory, connection, transaction) =>
            {
                using var select = connection.CreateCommand();
                select.Transaction = transaction;
                select.CommandText = "SELECT Id, Name FROM CommandBuilderTestRows WHERE Id = 1";
                using var adapter = factory.CreateDataAdapter()!;
                adapter.SelectCommand = select;
                using var builder = factory.CreateCommandBuilder()!;
                builder.DataAdapter = adapter;
                using var dataSet = new DataSet();
                var table = dataSet.Tables.Add("Table");
                Assert.Equal(1, adapter.Fill(table));
                table.Rows[0]["Name"] = "Updated";

                Assert.Equal(1, adapter.Update(dataSet));
                Assert.Equal(DataRowState.Unchanged, table.Rows[0].RowState);
                using var verify = connection.CreateCommand();
                verify.Transaction = transaction;
                verify.CommandText = "SELECT Name FROM CommandBuilderTestRows WHERE Id = 1";
                Assert.Equal("Updated", verify.ExecuteScalar());
            });
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0042")]
        private void VerifyAutomaticUpdatesAreTraced(bool useDataSet)
        {
            var executing = new List<(Guid Id, string Text)>();
            var executed = new List<(Guid Id, string Text, int RecordsAffected, ConnectionInfo? Connection, TransactionInfo? Transaction)>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                BeginTransaction = _ => { },
                RollbackTransaction = _ => { },
                CommandExecuting = info => executing.Add((info.ExecutionId, info.CommandText)),
                CommandExecuted = info => executed.Add((info.ExecutionId, info.CommandText, info.RecordsAffected, info.ConnectionInfo, info.TransactionInfo)),
                DataReaderClosed = _ => { },
            };
            RunWithProviders((factory, connection, transaction) =>
            {
                using var setup = connection.CreateCommand();
                setup.Transaction = transaction;
                setup.CommandText = "INSERT INTO CommandBuilderTestRows (Id, Name) VALUES (3, N'Original 2'), (4, N'Delete 2')";
                Assert.Equal(2, setup.ExecuteNonQuery());

                using var select = connection.CreateCommand();
                select.Transaction = transaction;
                select.CommandText = "SELECT Id, Name FROM CommandBuilderTestRows ORDER BY Id";
                using var adapter = factory.CreateDataAdapter()!;
                adapter.SelectCommand = select;
                using var builder = factory.CreateCommandBuilder()!;
                builder.DataAdapter = adapter;
                using var dataSet = new DataSet();
                var table = dataSet.Tables.Add("Table");
                Assert.Equal(4, useDataSet ? adapter.Fill(dataSet) : adapter.Fill(table));
                table.Rows[0]["Name"] = "Updated 1";
                table.Rows[1].Delete();
                table.Rows[2]["Name"] = "Updated 2";
                table.Rows[3].Delete();
                table.Rows.Add(5, "Inserted 1");
                table.Rows.Add(6, "Inserted 2");
                executing.Clear();
                executed.Clear();

                Assert.Equal(6, useDataSet ? adapter.Update(dataSet) : adapter.Update(table));
                using var verify = connection.CreateCommand();
                verify.Transaction = transaction;
                verify.CommandText = "SELECT Id, Name FROM CommandBuilderTestRows ORDER BY Id";
                using (var reader = verify.ExecuteReader())
                {
                    var rows = new List<(int Id, string Name)>();
                    while (reader.Read())
                        rows.Add((reader.GetInt32(0), reader.GetString(1)));
                    Assert.Equal(new[] { (1, "Updated 1"), (3, "Updated 2"), (5, "Inserted 1"), (6, "Inserted 2") }, rows);
                }

                if (factory is TracingProviderFactory)
                {
                    var statements = new[] { "UPDATE", "DELETE", "UPDATE", "DELETE", "INSERT", "INSERT" };
                    var commands = executing.Where(item => statements.Any(statement =>
                        item.Text.StartsWith(statement + " ", StringComparison.OrdinalIgnoreCase))).ToArray();
                    Assert.Equal(statements, commands.Select(item => item.Text.Split(' ')[0].ToUpperInvariant()));
                    Assert.Equal(6, commands.Select(item => item.Id).Distinct().Count());
                    foreach (var command in commands)
                    {
                        var completion = Assert.Single(executed, item => item.Id == command.Id);
                        Assert.Equal(command.Text, completion.Text);
                        Assert.Equal(1, completion.RecordsAffected);
                        Assert.Same(((TracingConnection)connection).Info, completion.Connection);
                        Assert.Same(((TracingTransaction)transaction).Info, completion.Transaction);
                    }
                }
                else
                {
                    Assert.Empty(executing);
                    Assert.Empty(executed);
                }
            }, handler);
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

        [Fact]
        public void CommandBuilderAutomaticCommandsDoNotReportDisposeLeaks()
        {
            var leaks = new List<string>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                BeginTransaction = _ => { },
                RollbackTransaction = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                DataReaderClosed = _ => { },
                DisposeLeakDetected = info => leaks.Add(info.Kind.ToString()),
            };
            var references = UseAutomaticCommands(handler);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            GC.WaitForPendingFinalizers();

            foreach (var reference in references)
                Assert.False(reference.IsAlive);
            Assert.Empty(leaks);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private List<WeakReference> UseAutomaticCommands(TestTraceHandler handler)
        {
            var references = new List<WeakReference>();
            RunWithProviders((factory, connection, transaction) =>
            {
                if (factory is not TracingProviderFactory)
                    return;

                using var select = connection.CreateCommand();
                select.Transaction = transaction;
                select.CommandText = "SELECT Id, Name FROM CommandBuilderTestRows ORDER BY Id";
                using var adapter = factory.CreateDataAdapter()!;
                adapter.SelectCommand = select;
                using var builder = factory.CreateCommandBuilder()!;
                builder.DataAdapter = adapter;
                using var table = new DataTable();
                Assert.Equal(2, adapter.Fill(table));
                table.Rows[0]["Name"] = "Updated";
                table.Rows[1].Delete();
                table.Rows.Add(3, "Inserted");
                Assert.Equal(3, adapter.Update(table));

                foreach (var command in new[] { builder.GetUpdateCommand(), builder.GetDeleteCommand(), builder.GetInsertCommand() })
                {
                    Assert.IsType<TracingCommand>(command);
                    Assert.IsType<TracingConnection>(command.Connection);
                    references.Add(new WeakReference(command));
                    references.Add(new WeakReference(command.Connection));
                }
            }, handler);
            Assert.Equal(6, references.Count);
            return references;
        }

        [Fact]
        public void CommandBuilderGeneratedCommandsUpdateRows()
        {
            UpdateRows(assignGeneratedCommands: true, useColumnsForParameterNames: false);
        }

        [Fact]
        public void CommandBuilderGeneratedCommandsWithColumnNamesUpdateRows()
        {
            UpdateRows(assignGeneratedCommands: true, useColumnsForParameterNames: true);
        }

        [Fact]
        public void CommandBuilderQuotesIdentifiers()
        {
            RunWithProviders((factory, connection, transaction) =>
            {
                using var builder = factory.CreateCommandBuilder()!;
                builder.QuotePrefix = "[";
                builder.QuoteSuffix = "]";
                Assert.Equal("[", builder.QuotePrefix);
                Assert.Equal("]", builder.QuoteSuffix);
                Assert.Equal("[Column]]Name]", builder.QuoteIdentifier("Column]Name"));
                Assert.Equal("Column]Name", builder.UnquoteIdentifier("[Column]]Name]"));
            });
        }

        [Fact]
        public void CommandBuilderRefreshSchemaUsesChangedSelectColumns()
        {
            RunWithProviders((factory, connection, transaction) =>
            {
                using var select = connection.CreateCommand();
                select.Transaction = transaction;
                select.CommandText = "SELECT Id FROM CommandBuilderTestRows";
                using var adapter = factory.CreateDataAdapter()!;
                adapter.SelectCommand = select;
                using var builder = factory.CreateCommandBuilder()!;
                builder.DataAdapter = adapter;

                var first = builder.GetInsertCommand();
                Assert.Contains(first.Parameters.Cast<DbParameter>(), parameter => parameter.SourceColumn == "Id");
                Assert.DoesNotContain(first.Parameters.Cast<DbParameter>(), parameter => parameter.SourceColumn == "Name");

                select.CommandText = "SELECT Id, Name FROM CommandBuilderTestRows";
                builder.RefreshSchema();
                var refreshed = builder.GetInsertCommand();
                Assert.Contains(refreshed.Parameters.Cast<DbParameter>(), parameter => parameter.SourceColumn == "Id");
                Assert.True(refreshed.Parameters.Cast<DbParameter>().Any(parameter => parameter.SourceColumn == "Name"),
                    $"{factory.GetType().Name}: refreshed command must include Name");
            });
        }

        [Fact]
        public void CommandBuilderRefreshSchemaUpdatesAutomaticCommands()
        {
            RunWithProviders((factory, connection, transaction) =>
            {
                using var select = connection.CreateCommand();
                select.Transaction = transaction;
                select.CommandText = "SELECT Id FROM CommandBuilderTestRows WHERE Id = 1";
                using var adapter = factory.CreateDataAdapter()!;
                adapter.SelectCommand = select;
                using var builder = factory.CreateCommandBuilder()!;
                builder.DataAdapter = adapter;

                using var first = new DataSet();
                Assert.Equal(1, adapter.Fill(first));
                first.Tables[0].Rows[0]["Id"] = 3;
                Assert.Equal(1, adapter.Update(first));

                select.CommandText = "SELECT Id, Name FROM CommandBuilderTestRows WHERE Id = 3";
                builder.RefreshSchema();
                using var refreshed = new DataSet();
                Assert.Equal(1, adapter.Fill(refreshed));
                refreshed.Tables[0].Rows[0]["Name"] = "Refreshed";
                Assert.Equal(1, adapter.Update(refreshed));

                using var verify = connection.CreateCommand();
                verify.Transaction = transaction;
                verify.CommandText = "SELECT Name FROM CommandBuilderTestRows WHERE Id = 3";
                Assert.Equal("Refreshed", verify.ExecuteScalar());
            });
        }

        private void UpdateConcurrentChange(ConflictOption conflictOption, bool expectConflict)
        {
            RunWithProviders((factory, connection, transaction) =>
            {
                using var select = connection.CreateCommand();
                select.Transaction = transaction;
                select.CommandText = "SELECT Id, Name FROM CommandBuilderTestRows WHERE Id = 1";
                using var adapter = factory.CreateDataAdapter()!;
                adapter.SelectCommand = select;
                using var builder = factory.CreateCommandBuilder()!;
                builder.DataAdapter = adapter;
                builder.ConflictOption = conflictOption;
                Assert.Equal(conflictOption, builder.ConflictOption);
                adapter.UpdateCommand = builder.GetUpdateCommand();

                using var table = new DataTable();
                Assert.Equal(1, adapter.Fill(table));
                table.Rows[0]["Name"] = "Client";
                using var concurrentUpdate = connection.CreateCommand();
                concurrentUpdate.Transaction = transaction;
                concurrentUpdate.CommandText = "UPDATE CommandBuilderTestRows SET Name = N'Server' WHERE Id = 1";
                Assert.Equal(1, concurrentUpdate.ExecuteNonQuery());

                if (expectConflict)
                {
                    Assert.Throws<DBConcurrencyException>(() => adapter.Update(table));
                    Assert.Equal(DataRowState.Modified, table.Rows[0].RowState);
                }
                else
                {
                    Assert.Equal(1, adapter.Update(table));
                    Assert.Equal(DataRowState.Unchanged, table.Rows[0].RowState);
                }

                using var verify = connection.CreateCommand();
                verify.Transaction = transaction;
                verify.CommandText = "SELECT Name FROM CommandBuilderTestRows WHERE Id = 1";
                Assert.Equal(expectConflict ? "Server" : "Client", verify.ExecuteScalar());
            });
        }

        [Fact]
        public void CommandBuilderCompareAllValuesDetectsConcurrentChanges()
        {
            UpdateConcurrentChange(ConflictOption.CompareAllSearchableValues, expectConflict: true);
        }

        [Fact]
        public void CommandBuilderOverwriteChangesUsesPrimaryKey()
        {
            UpdateConcurrentChange(ConflictOption.OverwriteChanges, expectConflict: false);
        }

        [Fact]
        public void CommandBuilderSetAllValuesUpdatesUnchangedColumns()
        {
            RunWithProviders((factory, connection, transaction) =>
            {
                using var select = connection.CreateCommand();
                select.Transaction = transaction;
                select.CommandText = "SELECT Id, Name FROM CommandBuilderTestRows WHERE Id = 1";
                using var adapter = factory.CreateDataAdapter()!;
                adapter.SelectCommand = select;
                using var builder = factory.CreateCommandBuilder()!;
                builder.DataAdapter = adapter;
                builder.ConflictOption = ConflictOption.OverwriteChanges;
                builder.SetAllValues = true;
                Assert.True(builder.SetAllValues);

                using var dataSet = new DataSet();
                Assert.Equal(1, adapter.Fill(dataSet));
                var row = dataSet.Tables[0].Rows[0];
                row["Id"] = 3;
                using var concurrentUpdate = connection.CreateCommand();
                concurrentUpdate.Transaction = transaction;
                concurrentUpdate.CommandText = "UPDATE CommandBuilderTestRows SET Name = N'Server' WHERE Id = 1";
                Assert.Equal(1, concurrentUpdate.ExecuteNonQuery());
                Assert.Equal(1, adapter.Update(dataSet));

                using var verify = connection.CreateCommand();
                verify.Transaction = transaction;
                verify.CommandText = "SELECT Name FROM CommandBuilderTestRows WHERE Id = 3";
                var actual = verify.ExecuteScalar();
                Assert.True(Equals("Original", actual), $"{factory.GetType().Name}: expected Original, actual {actual}");
            });
        }

        [Fact]
        public void CommandBuilderReassignsDataAdapter()
        {
            RunWithProviders((factory, connection, transaction) =>
            {
                using var firstSelect = connection.CreateCommand();
                firstSelect.Transaction = transaction;
                firstSelect.CommandText = "SELECT Id, Name FROM CommandBuilderTestRows WHERE Id = 1";
                using var secondSelect = connection.CreateCommand();
                secondSelect.Transaction = transaction;
                secondSelect.CommandText = "SELECT Id, Name FROM CommandBuilderTestRows WHERE Id = 2";
                using var firstAdapter = factory.CreateDataAdapter()!;
                firstAdapter.SelectCommand = firstSelect;
                using var secondAdapter = factory.CreateDataAdapter()!;
                secondAdapter.SelectCommand = secondSelect;
                using var builder = factory.CreateCommandBuilder()!;
                builder.DataAdapter = firstAdapter;
                Assert.Same(firstAdapter, builder.DataAdapter);
                builder.DataAdapter = secondAdapter;
                Assert.Same(secondAdapter, builder.DataAdapter);

                using var firstDataSet = new DataSet();
                using var secondDataSet = new DataSet();
                Assert.Equal(1, firstAdapter.Fill(firstDataSet));
                Assert.Equal(1, secondAdapter.Fill(secondDataSet));
                firstDataSet.Tables[0].Rows[0]["Name"] = "First";
                secondDataSet.Tables[0].Rows[0]["Name"] = "Second";
                Assert.Throws<InvalidOperationException>(() => firstAdapter.Update(firstDataSet));
                Assert.Equal(1, secondAdapter.Update(secondDataSet));

                using var verify = connection.CreateCommand();
                verify.Transaction = transaction;
                verify.CommandText = "SELECT Name FROM CommandBuilderTestRows WHERE Id = 2";
                Assert.Equal("Second", verify.ExecuteScalar());
            });
        }

        [Fact]
        public void CommandBuilderUpdatesNullableValues()
        {
            RunWithProviders((factory, connection, transaction) =>
            {
                using var select = connection.CreateCommand();
                select.Transaction = transaction;
                select.CommandText = "SELECT Id, Name FROM CommandBuilderTestRows WHERE Id = 1";
                using var adapter = factory.CreateDataAdapter()!;
                adapter.SelectCommand = select;
                using var builder = factory.CreateCommandBuilder()!;
                builder.DataAdapter = adapter;
                adapter.UpdateCommand = builder.GetUpdateCommand();

                using var table = new DataTable();
                Assert.Equal(1, adapter.Fill(table));
                table.Rows[0]["Name"] = DBNull.Value;
                Assert.Equal(1, adapter.Update(table));
                using var verify = connection.CreateCommand();
                verify.Transaction = transaction;
                verify.CommandText = "SELECT Name FROM CommandBuilderTestRows WHERE Id = 1";
                Assert.Equal(DBNull.Value, verify.ExecuteScalar());

                table.Rows[0]["Name"] = "Restored";
                Assert.Equal(1, adapter.Update(table));
                Assert.Equal("Restored", verify.ExecuteScalar());
            });
        }

        // 大文字と小文字を区別しないサーバー (インスタンス) の照合順序の SQL Server は、パラメーター名の大文字と小文字を区別しない。
        // データベースの照合順序は影響しない。
        // パラメーターを渡した実行が成功することでサーバーの挙動を確認し、既定の Named の展開結果がそれと一致することを確認する。
        // 前提: テスト用の SQL Server (Docker のコンテナー、Net35 では LocalDB) のサーバーの照合順序が、初期セットアップから変更されておらず、
        // 既定の大文字と小文字を区別しない照合順序 (CI) であること。区別する照合順序 (CS) では、パラメーターを渡した実行の時点で失敗する。
        [Fact]
        public void NamedExpansionMatchesCaseInsensitiveParameterNames()
        {
            var expanded = TestHelper.AssertExpandedCommandTextReturnsSameRow(SqlClientFactory.Instance, ConnectionString,
                "SELECT @ID AS Id, @name AS Name, @Name AS Name2",
                command =>
                {
                    TestHelper.AddParameter(command, "@id", DbType.Int32, 5);
                    TestHelper.AddParameter(command, "@NAME", DbType.String, "a");
                });
            Assert.Equal("SELECT 5 AS Id, 'a' AS Name, 'a' AS Name2", expanded);
        }

#if !NET35
        // Dapper はパラメーター名を記号なし (a, b) で登録するが、Named の展開は @a に記号ごと一致し、別名の A には一致しない。
        // 匿名型のプロパティは SQL 中の出現順と逆に宣言し、名前でバインドされていることも確認する。
        [Fact]
        public void DapperParametersWithoutPrefixAreExpanded()
        {
            var (row, expanded) = TestHelper.QueryWithExpandedCommandText(SqlClientFactory.Instance, ConnectionString, ParameterBindingMode.Named,
                connection => connection.QuerySingle<DapperRow>("SELECT @a AS A, @b AS B", new { b = "B", a = "A" }));
            Assert.Equal("A", row.A);
            Assert.Equal("B", row.B);
            Assert.Equal("SELECT 'A' AS A, 'B' AS B", expanded);
        }

        // Dapper はリストのパラメーター (IN @ids) を、要素ごとのパラメーターに置き換えてコマンドテキストを書き換える。
        [Fact]
        public void DapperListParametersAreExpanded()
        {
            var (count, expanded) = TestHelper.QueryWithExpandedCommandText(SqlClientFactory.Instance, ConnectionString, ParameterBindingMode.Named,
                connection => connection.ExecuteScalar<int>("SELECT COUNT(*) FROM (VALUES (1), (2), (3)) AS T(Id) WHERE Id IN @ids",
                    new { ids = new[] { 1, 3 } }));
            Assert.Equal(2, count);
            Assert.Equal("SELECT COUNT(*) FROM (VALUES (1), (2), (3)) AS T(Id) WHERE Id IN (1,3)", expanded);
        }

        private sealed class DapperRow
        {
            public string? A { get; set; }

            public string? B { get; set; }
        }
#else
        [Fact]
        // No test
        public void DapperParametersWithoutPrefixAreExpanded() { }

        [Fact]
        // No test
        public void DapperListParametersAreExpanded() { }
#endif

#if LIBRARY_NET
        // トレースしない場合と同じ列情報 (プロバイダー固有の DbColumn) が取得できることを確認する。
        // IDbColumnSchemaGenerator を実装していない DataReader では、GetColumnSchema は GetSchemaTable からの互換処理になる。
        [Fact]
        public void GetColumnSchemaReturnsSameColumnsAsInnerReader()
        {
            foreach (var behavior in new[] { CommandBehavior.Default, CommandBehavior.KeyInfo })
            {
                var expected = GetColumnSchema(SqlClientFactory.Instance, behavior, useAsync: false);
                Assert.True(expected.CanGetColumnSchema);

                var tracingFactory = new TracingProviderFactory(SqlClientFactory.Instance);
                AssertSameColumnSchema(expected, GetColumnSchema(tracingFactory, behavior, useAsync: false));
                AssertSameColumnSchema(expected, GetColumnSchema(tracingFactory, behavior, useAsync: true));
            }
        }

        private (bool CanGetColumnSchema, ReadOnlyCollection<DbColumn> Columns) GetColumnSchema(DbProviderFactory factory, CommandBehavior behavior, bool useAsync)
        {
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = ConnectionString;
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = @"
                CREATE TABLE #SchemaRows (
                    Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    Name NVARCHAR(50) NULL,
                    Amount DECIMAL(10,2) NOT NULL,
                    Created DATETIME2(3) NOT NULL,
                    Computed AS (Amount * 2)
                );";
            command.ExecuteNonQuery();
            command.CommandText = "SELECT Id, Name, Amount, Created, Computed, Name AS Alias FROM #SchemaRows";
            using var reader = command.ExecuteReader(behavior);
            var columns = useAsync
                ? reader.GetColumnSchemaAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult()
                : reader.GetColumnSchema();
            return (reader.CanGetColumnSchema(), columns);
        }

        private static void AssertSameColumnSchema((bool CanGetColumnSchema, ReadOnlyCollection<DbColumn> Columns) expected,
            (bool CanGetColumnSchema, ReadOnlyCollection<DbColumn> Columns) actual)
        {
            Assert.Equal(expected.CanGetColumnSchema, actual.CanGetColumnSchema);
            Assert.Equal(expected.Columns.Count, actual.Columns.Count);
            var properties = typeof(DbColumn).GetProperties().Where(p => p.GetIndexParameters().Length == 0).ToArray();
            for (int i = 0; i < expected.Columns.Count; i++)
            {
                var expectedColumn = expected.Columns[i];
                var actualColumn = actual.Columns[i];
                Assert.Equal(expectedColumn.GetType(), actualColumn.GetType());
                foreach (var property in properties)
                    Assert.True(Equals(property.GetValue(expectedColumn), property.GetValue(actualColumn)),
                        $"{expectedColumn.ColumnName}.{property.Name}: expected={property.GetValue(expectedColumn)}, actual={property.GetValue(actualColumn)}");
            }
        }
#endif
    }
}
