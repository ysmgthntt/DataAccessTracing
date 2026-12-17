using System.Configuration;
using System.Data;
using System.Data.Common;
using DAABLike;
using DataAccessTracing;

Console.WriteLine("Hello, World!");


// Commented out to show that ConfiguredTracingProviderFactory traces "ConfiguredConnection" with App.config only.
// When enabled, the providers registered in DbProviderFactories (including "DefaultConnection") are also traced.
/*
DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders();
DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders();
*/

var connectionSettings = ConfigurationManager.ConnectionStrings["DefaultConnection"];
var factory = DbProviderFactories.GetFactory(connectionSettings.ProviderName);
Console.WriteLine(factory.GetType().FullName);

var dummyFactory = DbProviderFactories.GetFactory("DummyFactory");
Console.WriteLine(dummyFactory.GetType().FullName);


using var connection = factory.CreateConnection();
connection.ConnectionString = connectionSettings.ConnectionString;
connection.Open();
using var command = connection.CreateCommand();
command.CommandText = "SELECT * FROM TestTable";
using var da = factory.CreateDataAdapter();
da.SelectCommand = command;
using var commandBuilder = factory.CreateCommandBuilder();
commandBuilder.DataAdapter = da;
using var updateCommand = commandBuilder.GetUpdateCommand();

Console.WriteLine(updateCommand.CommandText);


// DAABLike obtains the factory with DbProviderFactories.GetFactory using the providerName of the connection string,
// so it is traced through ConfiguredTracingProviderFactory without code changes.
var db = DatabaseFactory.CreateDatabase("ConfiguredConnection");
using var ds = db.ExecuteDataSet(CommandType.Text, "SELECT * FROM TestTable");
await AsyncDataAccess.ExecuteAsync();


class DummyFactory : DbProviderFactory
{
    public static readonly DummyFactory Instance = new();

    public DummyFactory()
    {
        Console.WriteLine("DummyFactory.ctor");
    }
}

// The caller method is resolved to ExecuteAsync instead of MoveNext when isAsyncCallerMethodResolutionEnabled is true.
static class AsyncDataAccess
{
    public static async Task ExecuteAsync()
    {
        var db = DatabaseFactory.CreateDatabase("ConfiguredConnection");
        await db.ExecuteScalarAsync(CommandType.Text, "SELECT COUNT(*) FROM TestTable");

        // Intentionally fails (TestTable has no NAME column). The command text written before execution shows
        // the value of @Password masked, because its name contains a sensitive keyword.
        try
        {
            using var command = db.GetSqlStringCommand("SELECT *, @Password AS Password FROM TestTable WHERE Id BETWEEN @StartId AND @EndId ORDER BY NAME");
            db.AddInParameter(command, "@StartId", DbType.Int32, 1);
            db.AddInParameter(command, "@EndId", DbType.Int32, 10);
            db.AddInParameter(command, "@Password", DbType.String, "secret");
            using var dr = await db.ExecuteReaderAsync(command);
        }
        catch
        {
            // DefaultDataAccessTraceHandler does not write command exceptions by default, so the exception is ignored here.
        }

        // Intentionally leaves connections open to exceed openConnectionCountThreshold (3).
        for (int i = 0; i < 4; i++)
            db.CreateConnection().Open();

        // Waits longer than longOpenConnectionThreshold (00:00:04) so that the connections above are reported as long open.
        Thread.Sleep(5000);
        await db.ExecuteScalarAsync(CommandType.Text, "SELECT COUNT(*) FROM TestTable");
    }
}
