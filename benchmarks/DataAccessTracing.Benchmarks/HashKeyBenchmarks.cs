using System.Text;
using BenchmarkDotNet.Attributes;
using DataAccessTracing.Internal;

namespace DataAccessTracing.Benchmarks
{
    // 内部のキーに使うハッシュ (SHA-256 の先頭 8 バイト) を作るコストを計測する。
    // N+1 問題の検出とリテラル違いの検出が、実行のたびに作る。
    [MemoryDiagnoser]
    public class HashKeyBenchmarks
    {
        private string _text = "";

        // ハッシュにする文字列 (ASCII の SQL) の長さ。
        [Params(120, 1000)]
        public int Length { get; set; }

        [GlobalSetup]
        public void Setup()
        {
            var sb = new StringBuilder("SELECT ");
            while (sb.Length < Length)
                sb.Append("T.Column").Append(sb.Length).Append(", ");
            _text = sb.ToString(0, Length);
        }

        [Benchmark]
        public long Compute() => HashKey.Compute(_text);
    }
}
