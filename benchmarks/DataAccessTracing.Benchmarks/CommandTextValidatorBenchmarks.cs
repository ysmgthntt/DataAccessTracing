using BenchmarkDotNet.Attributes;
using DataAccessTracing.Formatting;

namespace DataAccessTracing.Benchmarks
{
    // コマンドテキストの検証のコストを計測する (検証が有効な場合、実行のたびに行う)。
    // どちらの SQL も問題がなく、すべての検査を最後まで行う。
    [MemoryDiagnoser]
    public class CommandTextValidatorBenchmarks
    {
        // 結合、 WHERE、 IN リスト、 ORDER BY を含む SELECT 文 (約 300 文字)。
        private const string SelectSql =
            "SELECT T.Id, T.Name, T.Status, T.CreatedAt, U.Name AS UserName FROM Orders T INNER JOIN Users U ON U.Id = T.UserId "
            + "WHERE T.Status IN (1, 2, 3) AND T.CreatedAt >= '2026-01-01' AND U.Name LIKE @name AND T.Amount > 100.5 ORDER BY T.CreatedAt DESC";

        // SET 句と WHERE を含む UPDATE 文。
        private const string UpdateSql =
            "UPDATE Orders SET Status = @status, UpdatedAt = @now, UpdatedBy = @user WHERE Id = @id AND Version = @version";

        [Benchmark]
        public int Select() => CommandTextValidator.Validate(SelectSql, ParameterBindingMode.Named).Count();

        [Benchmark]
        public int Update() => CommandTextValidator.Validate(UpdateSql, ParameterBindingMode.Named).Count();
    }
}
