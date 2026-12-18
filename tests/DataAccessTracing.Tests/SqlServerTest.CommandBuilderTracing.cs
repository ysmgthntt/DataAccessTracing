using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class SqlServerTest
    {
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
    }
}
