using System.Data;
using System.Data.Common;
#if !NET35
using Microsoft.Data.SqlClient;
#else
using System.Data.SqlClient;
#endif

namespace DataAccessTracing.Tests
{
    public partial class SqlServerTest
    {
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
    }
}
