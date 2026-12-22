using System.Data;
using System.Reflection;
using BenchmarkDotNet.Attributes;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Internal;
using DataAccessTracing.Monitoring;

namespace DataAccessTracing.Benchmarks
{
    // 抑止の指定がある場合の、コマンドテキストの検証のコストを計測する (検証が有効な場合、実行のたびに行う)。
    // CommandTextHash は CommandExecutionInfo に保存されるため、実際の実行と同じく毎回作り、作成のコストも含めて計測する。
    [MemoryDiagnoser]
    public class ValidationSuppressionBenchmarks
    {
        // 検証に必要な語を含まず、字句に分けずに検証を終える SQL。
        private const string InsertSql = "INSERT INTO Users (Name, Email, Age) VALUES (@Name, @Email, @Age)";

        // 問題がなく、すべての検査を最後まで行う SQL。
        private const string SelectSql = "SELECT Id, Name FROM Users WHERE Id = @Id";

        // WHERE がなく、 MissingWhereClause として検出される SQL。
        private const string FullUpdateSql = "UPDATE Users SET IsActive = 0, UpdatedAt = @Now";

        private static readonly MethodBase s_callerMethod = typeof(ValidationSuppressionBenchmarks).GetMethod(nameof(SelectFromSuppressedCallerMethod))!;

        private static readonly IStopwatch s_stopwatch = SystemStopwatch.Factory();

        private readonly CommandInfo _commandInfo;

        // FullUpdateSql のハッシュを指定した設定。
        private readonly TracingContext _hashContext;

        // s_callerMethod を指定した設定。
        private readonly TracingContext _callerMethodContext;

        public ValidationSuppressionBenchmarks()
        {
            TracingContext context = CreateContext([], []);
            _commandInfo = new CommandInfo(context);
            _hashContext = CreateContext([CreateExecutionInfo(FullUpdateSql, context).CommandTextHash], []);
            _callerMethodContext = CreateContext([], [$"{typeof(ValidationSuppressionBenchmarks).FullName}.{s_callerMethod.Name}"]);
        }

        // ハッシュの指定に一致しないコマンド。検出しなければハッシュを計算しない。
        [Benchmark]
        public void InsertWithOtherHashSuppressed() => CreateExecutionInfo(InsertSql, _hashContext).Validate();

        [Benchmark]
        public void SelectWithOtherHashSuppressed() => CreateExecutionInfo(SelectSql, _hashContext).Validate();

        // ハッシュの指定で抑止されるコマンド。検出した後にハッシュを計算して判定する。
        [Benchmark]
        public void UpdateWithSuppressedHash() => CreateExecutionInfo(FullUpdateSql, _hashContext).Validate();

        // 呼び出し元メソッドの指定で抑止されるコマンド。検証の実行自体を省く。
        [Benchmark]
        public void SelectFromSuppressedCallerMethod() => CreateExecutionInfo(SelectSql, _callerMethodContext).Validate();

        private static TracingContext CreateContext(HashSet<string> commandTextHashes, HashSet<string> callerMethods)
            => new(new NullTraceHandler(), isCommandTextValidationEnabled: true,
                validationSuppression: new ValidationSuppression(commandTextHashes, callerMethods, [], []));

        // パラメーターの検証は無効で参照しないため、パラメーターの一覧は渡さない。
        private CommandExecutionInfo CreateExecutionInfo(string commandText, TracingContext context)
            => new(_commandInfo, null, null, commandText, CommandType.Text, null!, "ExecuteNonQuery", s_callerMethod, context, s_stopwatch);

        private sealed class NullTraceHandler : DataAccessTraceHandler
        {
        }
    }
}
