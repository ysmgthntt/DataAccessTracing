using System.Diagnostics;
using System.Reflection;
using BenchmarkDotNet.Attributes;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Benchmarks
{
    // 呼び出し元のメソッドを取得するコストを計測する (除外プレフィックスは既定値)。
    // StackTraceOnly はスタックトレースの取得だけのコストで、GetCallerMethod との差がフレームを走査するコストになる。
    [MemoryDiagnoser]
    public class GetCallerMethodBenchmarks
    {
        private readonly TracingContext _captureDisabled = new(new DefaultDataAccessTraceHandler(), isParameterValidationEnabled: false, isCallerMethodCaptureEnabled: false);
        private readonly TracingContext _captureEnabled = new(new DefaultDataAccessTraceHandler(), isParameterValidationEnabled: false);

        // ライブラリと利用者のコードの間にある、除外対象 (System.*) のフレーム数。
        [Params(0, 10)]
        public int ExcludedFrameCount { get; set; }

        [Benchmark(Baseline = true)]
        public MethodBase? CaptureDisabled() => System.Benchmarks.FrameNester.Call(ExcludedFrameCount, _captureDisabled);

        [Benchmark]
        public StackTrace StackTraceOnly() => System.Benchmarks.FrameNester.CaptureStackTrace(ExcludedFrameCount);

        [Benchmark]
        public MethodBase? GetCallerMethod() => System.Benchmarks.FrameNester.Call(ExcludedFrameCount, _captureEnabled);
    }
}
