using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using BenchmarkDotNet.Attributes;

namespace DataAccessTracing.Benchmarks
{
    // async メソッドのステートマシンから元のメソッドを引く処理を、キャッシュの持ち方ごとに比べる。
    // ConditionalWeakTable が CallerMethodResolver の方式で、ConcurrentDictionary はアンロードを妨げるため置き換える前の方式。
    // StackTrace は呼び出し元の取得で必ず発生するコストで、各方式の差が全体から見て意味を持つかの目安にする。
    [MemoryDiagnoser]
    public class AsyncMethodCacheBenchmarks
    {
        private static readonly ConcurrentDictionary<Type, MethodBase?> s_concurrentDictionary = new();
        private static readonly ConditionalWeakTable<Type, MethodBase?> s_conditionalWeakTable = new();

        private Type _stateMachineType = null!;

        // ステートマシンを含む型のメソッド数。キャッシュなしの場合はこの数に比例して遅くなる。
        // メソッド数の影響だけを比べるため、どちらの型も GetAsync を最後に置き、全メソッドを調べる最悪のケースにそろえる。
        [Params(3, 30)]
        public int MethodCount { get; set; }

        [GlobalSetup]
        public void Setup()
        {
            var type = MethodCount == 3 ? typeof(SmallRepository) : typeof(LargeRepository);
            var method = type.GetMethod("GetAsync")!;
            _stateMachineType = method.GetCustomAttribute<AsyncStateMachineAttribute>()!.StateMachineType;
            if (FindAsyncMethod(_stateMachineType) != method)
                throw new InvalidOperationException("The async method could not be resolved.");
        }

        [Benchmark]
        public StackTrace StackTrace() => new();

        [Benchmark]
        public MethodBase? NoCache() => FindAsyncMethod(_stateMachineType);

        [Benchmark]
        public MethodBase? ConcurrentDictionary() => s_concurrentDictionary.GetOrAdd(_stateMachineType, FindAsyncMethod);

        [Benchmark(Baseline = true)]
        public MethodBase? ConditionalWeakTable() => s_conditionalWeakTable.GetValue(_stateMachineType, FindAsyncMethod);

        // CallerMethodResolver.FindAsyncMethod と同じ処理。
        private static MethodBase? FindAsyncMethod(Type stateMachineType)
        {
            var parentType = stateMachineType.DeclaringType;
            if (parentType is null || parentType.Name.StartsWith("<>", StringComparison.Ordinal))
                return null;

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            foreach (var candidate in parentType.GetMethods(flags))
            {
                foreach (StateMachineAttribute attribute in candidate.GetCustomAttributes(typeof(StateMachineAttribute), false))
                {
                    if (attribute.StateMachineType == stateMachineType)
                        return candidate;
                }
            }
            return null;
        }

#pragma warning disable CA1822, IDE0051
        private sealed class SmallRepository
        {
            public void M01() { }
            public void M02() { }
            public async Task<int> GetAsync() { await Task.Yield(); return 0; }
        }

        private sealed class LargeRepository
        {
            public void M01() { }
            public void M02() { }
            public void M03() { }
            public void M04() { }
            public void M05() { }
            public void M06() { }
            public void M07() { }
            public void M08() { }
            public void M09() { }
            public void M10() { }
            public void M11() { }
            public void M12() { }
            public void M13() { }
            public void M14() { }
            public void M15() { }
            public void M16() { }
            public void M17() { }
            public void M18() { }
            public void M19() { }
            public void M20() { }
            public void M21() { }
            public void M22() { }
            public void M23() { }
            public void M24() { }
            public void M25() { }
            public void M26() { }
            public void M27() { }
            public void M28() { }
            public void M29() { }
            public async Task<int> GetAsync() { await Task.Yield(); return 0; }
        }
#pragma warning restore CA1822, IDE0051
    }
}
