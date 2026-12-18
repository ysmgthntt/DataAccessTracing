using System.Data;
using System.Data.Common;

namespace DataAccessTracing.Tests
{
    public partial class SqlServerTest
    {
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
    }
}
