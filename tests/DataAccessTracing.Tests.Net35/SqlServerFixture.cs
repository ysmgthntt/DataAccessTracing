using System.Data.SqlClient;

namespace DataAccessTracing.Tests.Net35
{
    public class SqlServerFixture : IDisposable
    {
        private const string TestDatabaseName = "DataAccessTracingTestDB";

        public string ConnectionString { get; }

        public SqlServerFixture()
        {
            ConnectionString = $@"Server=(localdb)\MSSQLLocalDB;Integrated Security=True;Database={TestDatabaseName};";

            EnsureDatabaseCreated();
            InitializeSchemaAndData();
        }

        private void EnsureDatabaseCreated()
        {
            using var connection = new SqlConnection(@"Server=(localdb)\MSSQLLocalDB;Integrated Security=True;Database=master;");
            connection.Open();
            using var checkCommand = new SqlCommand($"SELECT DB_ID('{TestDatabaseName}')", connection);
            var result = checkCommand.ExecuteScalar();
            bool exists = (result != DBNull.Value && result != null);
            if (!exists)
            {
                using var createCommand = new SqlCommand($"CREATE DATABASE [{TestDatabaseName}]", connection);
                createCommand.ExecuteNonQuery();
            }
        }

        private void InitializeSchemaAndData()
        {
            string[] testTables = ["CommandBuilderTestRows", "#CommandBuilderTransactionRows"];

            using var connection = new SqlConnection(ConnectionString);
            connection.Open();

            using var command = new SqlCommand("", connection);
            foreach (var table in testTables)
            {
                command.CommandText = $"DROP TABLE IF EXISTS {table}";
                command.ExecuteNonQuery();
            }
        }

        public void Dispose()
        {
        }
    }
}
