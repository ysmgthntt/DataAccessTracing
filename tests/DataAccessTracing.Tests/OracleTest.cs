using System.Data.Common;
using Dapper;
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

        // 同じ名前のプレースホルダーが複数回出てくる場合も、名前バインドでは同じパラメーターの値が入り、展開結果もそれと一致する。
        [Fact]
        public void DapperBindsRepeatedPlaceholdersByName()
        {
            var (row, expanded) = Query(new BindByNameOracleClientFactory(), ParameterBindingMode.Named, RepeatedCommandText);
            Assert.Equal("A", row.A);
            Assert.Equal("B", row.B);
            Assert.Equal("A", row.A2);
            Assert.Equal("SELECT 'A' AS A, 'B' AS B, 'A' AS A2 FROM DUAL", expanded);
        }

        // 位置バインドで同じ名前が複数回出てくる場合、Dapper は名前ごとに 1 つだけパラメーターを追加するため、パラメーターが不足する。
        // Oracle はパラメーターを使い切った後、既に出てきた名前にその名前の最初の値を使うため、:a の 2 回目にも 1 回目と同じ値が入る。
        // 展開結果がそれと一致することを確認する。
        [Fact]
        public void DapperBindsRepeatedPlaceholdersByPosition()
        {
            var (row, expanded) = Query(OracleClientFactory.Instance, ParameterBindingMode.OraclePositional, RepeatedCommandText);
            Assert.Equal("B", row.A);
            Assert.Equal("A", row.B);
            Assert.Equal("B", row.A2);
            Assert.Equal("SELECT 'B' AS A, 'A' AS B, 'B' AS A2 FROM DUAL", expanded);
        }

        private const string RepeatedCommandText = "SELECT :a AS A, :b AS B, :a AS A2 FROM DUAL";

        private (Row Row, string Expanded) Query(DbProviderFactory innerFactory, ParameterBindingMode bindingMode, string commandText = CommandText)
            => TestHelper.QueryWithExpandedCommandText(innerFactory, ConnectionString, bindingMode,
                connection => connection.QuerySingle<Row>(commandText, s_parameters));

        // 名前バインドを設定した接続を作成するファクトリー。接続から作成したコマンドは接続の BindByName を引き継ぐ。
        private sealed class BindByNameOracleClientFactory : DbProviderFactory
        {
            public override DbConnection CreateConnection() => new OracleConnection { BindByName = true };
        }

        private sealed class Row
        {
            public string? A { get; set; }

            public string? B { get; set; }

            public string? A2 { get; set; }
        }
    }
}
