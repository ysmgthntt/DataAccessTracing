using System.Data.Common;
using Microsoft.Extensions.Configuration;

namespace ILoggerSample
{
    /// <summary>
    /// Data access code that only depends on the injected <see cref="DbProviderFactory"/>
    /// and does not need to know that tracing is enabled.
    /// </summary>
    public sealed class UserRepository
    {
        private readonly DbProviderFactory _factory;
        private readonly string _connectionString;

        public UserRepository(DbProviderFactory factory, IConfiguration configuration)
        {
            _factory = factory;
            _connectionString = configuration.GetConnectionString("Sample")
                ?? throw new InvalidOperationException("Connection string 'Sample' is not configured.");
        }

        public DbConnection OpenConnection()
        {
            DbConnection connection = _factory.CreateConnection()
                ?? throw new InvalidOperationException("The provider factory does not support connections.");
            connection.ConnectionString = _connectionString;
            connection.Open();
            return connection;
        }

        public void CreateSchema()
        {
            using DbConnection connection = OpenConnection();
            using DbCommand command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Users (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Password TEXT NOT NULL)";
            command.ExecuteNonQuery();
        }

        public void AddUser(string name, string password)
        {
            using DbConnection connection = OpenConnection();
            using DbTransaction transaction = connection.BeginTransaction();
            using (DbCommand command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "INSERT INTO Users (Name, Password) VALUES (@Name, @Password)";
                AddParameter(command, "@Name", name);
                // The value is masked as '***' in the log because the parameter name contains "Password".
                AddParameter(command, "@Password", password);
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        public List<long> FindIdsByName(string name)
        {
            using DbConnection connection = OpenConnection();
            using DbCommand command = connection.CreateCommand();
            command.CommandText = "SELECT Id FROM Users WHERE Name = @Name";
            AddParameter(command, "@Name", name);

            var ids = new List<long>();
            using DbDataReader reader = command.ExecuteReader();
            while (reader.Read())
                ids.Add(reader.GetInt64(0));
            return ids;
        }

        // ---- Intentional mistakes to show detections ----

        // The connection is also reported as unused, because no command is executed on it.
        public void CreateUnusedCommand()
        {
            using DbConnection connection = OpenConnection();
            using DbCommand command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM Users";
        }

        public object? CountUsersWithUnreferencedParameter()
        {
            using DbConnection connection = OpenConnection();
            using DbCommand command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM Users";
            AddParameter(command, "@Name", "Alice");
            return command.ExecuteScalar();
        }

        public object? QueryMissingTable()
        {
            using DbConnection connection = OpenConnection();
            using DbCommand command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM MissingTable";
            return command.ExecuteScalar();
        }

        private static void AddParameter(DbCommand command, string name, object value)
        {
            DbParameter parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
    }
}
