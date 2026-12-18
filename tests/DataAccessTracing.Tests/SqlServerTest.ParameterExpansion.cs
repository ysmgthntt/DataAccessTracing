using System.Data;
#if !NET35
using Dapper;
using Microsoft.Data.SqlClient;
#else
using System.Data.SqlClient;
#endif

namespace DataAccessTracing.Tests
{
    public partial class SqlServerTest
    {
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
    }
}
