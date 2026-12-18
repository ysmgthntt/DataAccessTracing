#if LIBRARY_NET
using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace DataAccessTracing.Tests
{
    public partial class SqlServerTest
    {
        // トレースしない場合と同じ列情報 (プロバイダー固有の DbColumn) が取得できることを確認する。
        // IDbColumnSchemaGenerator を実装していない DataReader では、GetColumnSchema は GetSchemaTable からの互換処理になる。
        [Fact]
        public void GetColumnSchemaReturnsSameColumnsAsInnerReader()
        {
            foreach (var behavior in new[] { CommandBehavior.Default, CommandBehavior.KeyInfo })
            {
                var expected = GetColumnSchema(SqlClientFactory.Instance, behavior, useAsync: false);
                Assert.True(expected.CanGetColumnSchema);

                var tracingFactory = new TracingProviderFactory(SqlClientFactory.Instance);
                AssertSameColumnSchema(expected, GetColumnSchema(tracingFactory, behavior, useAsync: false));
                AssertSameColumnSchema(expected, GetColumnSchema(tracingFactory, behavior, useAsync: true));
            }
        }

        private (bool CanGetColumnSchema, ReadOnlyCollection<DbColumn> Columns) GetColumnSchema(DbProviderFactory factory, CommandBehavior behavior, bool useAsync)
        {
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = ConnectionString;
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = @"
                CREATE TABLE #SchemaRows (
                    Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
                    Name NVARCHAR(50) NULL,
                    Amount DECIMAL(10,2) NOT NULL,
                    Created DATETIME2(3) NOT NULL,
                    Computed AS (Amount * 2)
                );";
            command.ExecuteNonQuery();
            command.CommandText = "SELECT Id, Name, Amount, Created, Computed, Name AS Alias FROM #SchemaRows";
            using var reader = command.ExecuteReader(behavior);
            var columns = useAsync
                ? reader.GetColumnSchemaAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult()
                : reader.GetColumnSchema();
            return (reader.CanGetColumnSchema(), columns);
        }

        private static void AssertSameColumnSchema((bool CanGetColumnSchema, ReadOnlyCollection<DbColumn> Columns) expected,
            (bool CanGetColumnSchema, ReadOnlyCollection<DbColumn> Columns) actual)
        {
            Assert.Equal(expected.CanGetColumnSchema, actual.CanGetColumnSchema);
            Assert.Equal(expected.Columns.Count, actual.Columns.Count);
            var properties = typeof(DbColumn).GetProperties().Where(p => p.GetIndexParameters().Length == 0).ToArray();
            for (int i = 0; i < expected.Columns.Count; i++)
            {
                var expectedColumn = expected.Columns[i];
                var actualColumn = actual.Columns[i];
                Assert.Equal(expectedColumn.GetType(), actualColumn.GetType());
                foreach (var property in properties)
                    Assert.True(Equals(property.GetValue(expectedColumn), property.GetValue(actualColumn)),
                        $"{expectedColumn.ColumnName}.{property.Name}: expected={property.GetValue(expectedColumn)}, actual={property.GetValue(actualColumn)}");
            }
        }
    }
}
#endif
