using System.Reflection;
using BenchmarkDotNet.Attributes;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Benchmarks
{
    // 既定のプレフィックスの固定の判定と、同じ内容のプレフィックスを配列で指定した場合の判定のコストを比較する。
    [MemoryDiagnoser]
    public class GetCallerMethodBenchmarks
    {
        private readonly TracingContext _captureDisabled = new(new DefaultDataAccessTraceHandler(), false, isCallerMethodCaptureEnabled: false);
        private readonly TracingContext _defaultPrefixes = new(new DefaultDataAccessTraceHandler(), false);
        private readonly TracingContext _arrayPrefixes = new(new DefaultDataAccessTraceHandler(), false, stackTraceExcludedNamespacePrefixes: ["System.", "Microsoft."]);

        // ライブラリと利用者のコードの間にある、除外対象 (System.*) のフレーム数。
        [Params(0, 10)]
        public int ExcludedFrameCount { get; set; }

        [Benchmark(Baseline = true)]
        public MethodBase? CaptureDisabled() => System.Benchmarks.FrameNester.Call(ExcludedFrameCount, _captureDisabled);

        [Benchmark]
        public MethodBase? DefaultPrefixes() => System.Benchmarks.FrameNester.Call(ExcludedFrameCount, _defaultPrefixes);

        [Benchmark]
        public MethodBase? ArrayPrefixes() => System.Benchmarks.FrameNester.Call(ExcludedFrameCount, _arrayPrefixes);
    }
}
