using System.Data;
using System.Text;
using BenchmarkDotNet.Attributes;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Formatting;

namespace DataAccessTracing.Benchmarks
{
    // パラメーターを値に置き換える展開のコストを計測する (既定のハンドラーが実行のたびに行う)。
    // コマンドテキストは、取得する列の一覧と、パラメーターごとの条件からなる SELECT 文にする。
    [MemoryDiagnoser]
    public class CommandTextExpansionBenchmarks
    {
        private readonly TracingContext _namedContext = new(new DefaultDataAccessTraceHandler());
        private readonly TracingContext _positionalContext = new(new DefaultDataAccessTraceHandler(), ParameterBindingMode.Positional);

        private string _namedCommandText = "";
        private string _positionalCommandText = "";
        private ParameterInfo[] _parameters = [];

        [Params(1, 10, 50)]
        public int ParameterCount { get; set; }

        [GlobalSetup]
        public void Setup()
        {
            var columns = string.Join(", ", Enumerable.Range(0, 20).Select(i => $"T.Column{i}"));
            var named = new StringBuilder($"SELECT {columns} FROM Table1 T WHERE 1 = 1");
            var positional = new StringBuilder(named.ToString());
            _parameters = new ParameterInfo[ParameterCount];
            for (int i = 0; i < ParameterCount; i++)
            {
                named.Append($" AND T.Column{i % 20} = @param{i}");
                positional.Append($" AND T.Column{i % 20} = ?");
                _parameters[i] = new ParameterInfo($"@param{i}", i, DbType.Int32, ParameterDirection.Input);
            }
            _namedCommandText = named.ToString();
            _positionalCommandText = positional.ToString();
        }

        [Benchmark]
        public string Named() => new CommandTextExpansion(_namedCommandText, CommandType.Text, _parameters, _namedContext).Text;

        [Benchmark]
        public string Positional() => new CommandTextExpansion(_positionalCommandText, CommandType.Text, _parameters, _positionalContext).Text;
    }
}
