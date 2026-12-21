using BenchmarkDotNet.Attributes;
using DataAccessTracing.Formatting;

namespace DataAccessTracing.Benchmarks
{
    // パラメーター名が機密かを判定するコストを計測する (展開で値を書き込むパラメーターごとに行う)。
    // 同じ名前を繰り返し判定するため、 2 回目以降の判定 (実行を繰り返したときの状態) を計測することになる。
    [MemoryDiagnoser]
    public class SensitiveParameterMaskingBenchmarks
    {
        private readonly SensitiveParameterMasking _masking = new(SensitiveParameterMasking.DefaultKeywords, false);

        // 機密でない名前 4 つと、機密の名前 1 つ。
        private readonly string[] _names = ["@CustomerId", "@OrderDate", "@StatusCode", "@UserName", "@Password"];

        [Benchmark]
        public int IsSensitive()
        {
            int count = 0;
            foreach (var name in _names)
            {
                if (_masking.IsSensitive(name))
                    count++;
            }
            return count;
        }
    }
}
