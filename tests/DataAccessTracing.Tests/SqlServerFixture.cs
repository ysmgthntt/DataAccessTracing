using Testcontainers.MsSql;

namespace DataAccessTracing.Tests
{
    public class SqlServerFixture : IAsyncLifetime
    {
        private readonly MsSqlContainer _msSqlContainer = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-CU14-ubuntu-22.04")
            .Build();

        public async ValueTask InitializeAsync()
        {
            await _msSqlContainer.StartAsync();
        }

        public ValueTask DisposeAsync()
        {
            return _msSqlContainer.DisposeAsync();
        }

        public string ConnectionString => _msSqlContainer.GetConnectionString();
    }
}
