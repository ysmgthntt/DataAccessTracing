using System.Data.Common;
using Dapper;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;
using Oracle.ManagedDataAccess.Client;
using Testcontainers.Oracle;

namespace DataAccessTracing.Tests
{
    public class OracleFixture : IAsyncLifetime
    {
        private readonly OracleContainer _oracleContainer = new OracleBuilder("gvenzl/oracle-free:23-slim-faststart")
            .Build();

        public async ValueTask InitializeAsync()
        {
            await _oracleContainer.StartAsync();
        }

        public ValueTask DisposeAsync()
        {
            return _oracleContainer.DisposeAsync();
        }

        public string ConnectionString => _oracleContainer.GetConnectionString();
    }

    public class OracleTest(OracleFixture fixture) : IClassFixture<OracleFixture>
    {
        private string ConnectionString { get; } = fixture.ConnectionString;

        // Dapper の匿名型のパラメーターはプロパティの宣言順に追加されるため、SQL 中の出現順と逆に宣言する。
        // 名前でバインドされれば :a に "A" が、位置でバインドされれば :a に "B" が入る。
        private const string CommandText = "SELECT :a AS A, :b AS B FROM DUAL";

        private static readonly object s_parameters = new { b = "B", a = "A" };

        // 接続で名前バインドを設定していれば、ラップしたコマンドでも Dapper で名前バインドになる。
        // OracleConfiguration.BindByName は接続を一度開くと変更できないため、同じく接続に引き継がれる OracleConnection.BindByName で確認する。
        // Dapper はパラメーター名を記号なし (a, b) で登録するが、Named の展開は :a に記号ごと一致し、別名の A には一致しない。
        [Fact]
        public void DapperBindsByNameWhenBindByNameIsConfigured()
        {
            var (row, expanded) = Query(new BindByNameOracleClientFactory(), ParameterBindingMode.Named);
            Assert.Equal("A", row.A);
            Assert.Equal("B", row.B);
            Assert.Equal("SELECT 'A' AS A, 'B' AS B FROM DUAL", expanded);
        }

        // Dapper はコマンドの型に BindByName プロパティがあれば true にするが、TracingCommand には中継するプロパティがない。
        // そのため、名前バインドを設定していなければ位置バインドになる (現状の仕様として確認する)。
        [Fact]
        public void DapperBindsByPositionWithoutBindByNameConfiguration()
        {
            var (row, expanded) = Query(OracleClientFactory.Instance, ParameterBindingMode.OraclePositional);
            Assert.Equal("B", row.A);
            Assert.Equal("A", row.B);
            Assert.Equal("SELECT 'B' AS A, 'A' AS B FROM DUAL", expanded);
        }

        private (Row Row, string? Expanded) Query(DbProviderFactory innerFactory, ParameterBindingMode bindingMode)
        {
            string? expanded = null;
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info => expanded = info.GetParameterExpandedCommandText(),
                CommandExecuted = _ => { },
                DataReaderClosed = _ => { },
                InvalidParameterDetected = details => throw new InvalidParameterException(details),
            };
            var options = new DataAccessTracingOptions
            {
                TraceHandler = handler,
                IsParameterValidationEnabled = true,
                ParameterBindingMode = bindingMode,
            };
            var factory = new TracingProviderFactory(innerFactory, options);
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = ConnectionString;
            connection.Open();
            var row = connection.QuerySingle<Row>(CommandText, s_parameters);
            return (row, expanded);
        }

        // 名前バインドを設定した接続を作成するファクトリー。接続から作成したコマンドは接続の BindByName を引き継ぐ。
        private sealed class BindByNameOracleClientFactory : DbProviderFactory
        {
            public override DbConnection CreateConnection() => new OracleConnection { BindByName = true };
        }

        private sealed class Row
        {
            public string? A { get; set; }

            public string? B { get; set; }
        }
    }
}
