using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Internal;
#if NET
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
#endif

namespace DataAccessTracing.Tests
{
    public partial class DataAccessTraceTest
    {
        internal static TracingContext GlobalContext { get; } = new(new DefaultDataAccessTraceHandler(), isParameterValidationEnabled: false);

        [Fact]
        public void GetCallerMethodTest()
        {
            Assert.Equal(nameof(GetCallerMethodTest), CallerMethodResolver.GetCallerMethod(0, GlobalContext)?.Name);
#pragma warning disable IDE0039
            Func<string?> getCallerMethodNameFunc = () => CallerMethodResolver.GetCallerMethod(0, GlobalContext)?.Name;
#pragma warning restore IDE0039
            Assert.Equal(nameof(GetCallerMethodTest), getCallerMethodNameFunc());
            static string? GetCallerMethodName()
                => CallerMethodResolver.GetCallerMethod(0, GlobalContext)?.Name;
            Assert.True(GetCallerMethodName()?.Contains(nameof(GetCallerMethodTest)) ?? false);
            var programMainMethod = Program.GetCallerMethod();
            Assert.Equal("Program", programMainMethod?.DeclaringType?.Name);
            Assert.True(programMainMethod?.Name?.Contains('<') ?? false);
        }

        private static class Program
        {
            public static MethodBase? GetCallerMethod()
            {
                // Release ビルドでインライン化や末尾呼び出しの最適化によりフレームが消えないようにする。
                [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
                static MethodBase? GetCallerMethodCore()
                    => CallerMethodResolver.GetCallerMethod(0, GlobalContext);

                return GetCallerMethodCore();
            }
        }

        [Fact]
#if !NET35
        public async Task GetCallerMethodAsyncTest()
        {
            static async Task<MethodBase?> GetCallerMethodAsync()
                => CallerMethodResolver.GetCallerMethod(0, GlobalContext);
            var method = await GetCallerMethodAsync();
            var declaringType = method?.DeclaringType;
            var fullName = declaringType?.FullName;
            Assert.True(fullName?.StartsWith("DataAccessTracing.Tests.DataAccessTraceTest") ?? false);
            Assert.True(fullName?.Contains(nameof(GetCallerMethodAsyncTest)) ?? false);
            Assert.True(fullName?.Contains('<') ?? false);
        }
#else
        public void GetCallerMethodAsyncTest() { }
#endif

#if !NET35
        private static TracingContext AsyncResolutionContext { get; } = new(new DefaultDataAccessTraceHandler(), isAsyncCallerMethodResolutionEnabled: true);

        private const BindingFlags AllDeclared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        private static class AsyncCallers
        {
            // await の前 (元のメソッドから同期的に呼ばれる) と後 (元のメソッドのフレームがない) の両方で取得する。
            public static async Task<(MethodBase? BeforeAwait, MethodBase? AfterAwait)> GetCallerMethodsAsync(TracingContext context)
            {
                var beforeAwait = CallerMethodResolver.GetCallerMethod(0, context);
                await Task.Delay(1).ConfigureAwait(false);
                var afterAwait = CallerMethodResolver.GetCallerMethod(0, context);
                return (beforeAwait, afterAwait);
            }

            // オーバーロードがあっても、ステートマシンの型で区別できる。
            public static async Task<MethodBase?> OverloadAsync(TracingContext context)
            {
                await Task.Delay(1).ConfigureAwait(false);
                return CallerMethodResolver.GetCallerMethod(0, context);
            }

            public static async Task<MethodBase?> OverloadAsync(TracingContext context, int _)
            {
                await Task.Delay(1).ConfigureAwait(false);
                return CallerMethodResolver.GetCallerMethod(0, context);
            }

            public static async Task<MethodBase?> GenericMethodAsync<T>(TracingContext context)
            {
                await Task.Delay(1).ConfigureAwait(false);
                return CallerMethodResolver.GetCallerMethod(0, context);
            }

            // 非同期の反復子は、列挙する側の MoveNextAsync から再開されるステートマシンの MoveNext で取得する。
            public static async IAsyncEnumerable<MethodBase?> AsyncIterator(TracingContext context)
            {
                yield return CallerMethodResolver.GetCallerMethod(0, context);
                await Task.Delay(1).ConfigureAwait(false);
                yield return CallerMethodResolver.GetCallerMethod(0, context);
            }
        }

        private static class GenericAsyncCaller<T>
        {
            public static async Task<MethodBase?> GetCallerMethodAsync(TracingContext context)
            {
                await Task.Delay(1).ConfigureAwait(false);
                return CallerMethodResolver.GetCallerMethod(0, context);
            }
        }

        [Fact]
        public async Task GetCallerMethodReturnsMoveNextWhenAsyncResolutionIsDisabled()
        {
            var (beforeAwait, afterAwait) = await AsyncCallers.GetCallerMethodsAsync(GlobalContext);
            Assert.Equal("MoveNext", beforeAwait?.Name);
            Assert.Equal("MoveNext", afterAwait?.Name);
        }

        [Fact]
        public async Task GetCallerMethodResolvesAsyncMethod()
        {
            var expected = typeof(AsyncCallers).GetMethod(nameof(AsyncCallers.GetCallerMethodsAsync));
            var (beforeAwait, afterAwait) = await AsyncCallers.GetCallerMethodsAsync(AsyncResolutionContext);
            Assert.Equal(expected, beforeAwait);
            Assert.Equal(expected, afterAwait);
            // 2 回目以降はキャッシュから同じ結果を返す。
            (beforeAwait, afterAwait) = await AsyncCallers.GetCallerMethodsAsync(AsyncResolutionContext);
            Assert.Equal(expected, beforeAwait);
            Assert.Equal(expected, afterAwait);
        }

        [Fact]
        public async Task GetCallerMethodResolvesAsyncOverloads()
        {
            var overloads = typeof(AsyncCallers).GetMethods().Where(m => m.Name == nameof(AsyncCallers.OverloadAsync)).ToArray();
            var withoutInt = Assert.Single(overloads, m => m.GetParameters().Length == 1);
            var withInt = Assert.Single(overloads, m => m.GetParameters().Length == 2);
            Assert.Equal(withoutInt, await AsyncCallers.OverloadAsync(AsyncResolutionContext));
            Assert.Equal(withInt, await AsyncCallers.OverloadAsync(AsyncResolutionContext, 0));
        }

        [Fact]
        public async Task GetCallerMethodResolvesGenericAsyncMethods()
        {
            var method = await AsyncCallers.GenericMethodAsync<int>(AsyncResolutionContext);
            Assert.Equal(typeof(AsyncCallers).GetMethod(nameof(AsyncCallers.GenericMethodAsync)), method);

            // 参照型 (共有コード) と値型 (専用コード) のどちらで実体化しても、型定義のメソッドに解決する。
            var expected = typeof(GenericAsyncCaller<>).GetMethod(nameof(GenericAsyncCaller<>.GetCallerMethodAsync));
            Assert.Equal(expected, await GenericAsyncCaller<string>.GetCallerMethodAsync(AsyncResolutionContext));
            Assert.Equal(expected, await GenericAsyncCaller<int>.GetCallerMethodAsync(AsyncResolutionContext));
        }

        [Fact]
        public async Task GetCallerMethodResolvesAsyncIterator()
        {
            var expected = typeof(AsyncCallers).GetMethod(nameof(AsyncCallers.AsyncIterator));
            var methods = new List<MethodBase?>();
            await foreach (var method in AsyncCallers.AsyncIterator(AsyncResolutionContext))
                methods.Add(method);
            Assert.Equal([expected, expected], methods);

            // 無効の場合は MoveNext のまま返す。
            methods.Clear();
            await foreach (var method in AsyncCallers.AsyncIterator(GlobalContext))
                methods.Add(method);
            Assert.All(methods, method => Assert.Equal("MoveNext", method?.Name));
            Assert.Equal(2, methods.Count);
        }

        [Fact]
        public async Task GetCallerMethodResolvesAsyncLocalFunction()
        {
            static async Task<MethodBase?> LocalFunctionAsync()
            {
                await Task.Delay(1).ConfigureAwait(false);
                return CallerMethodResolver.GetCallerMethod(0, AsyncResolutionContext);
            }
            var method = await LocalFunctionAsync();
            var expected = Assert.Single(typeof(DataAccessTraceTest).GetMethods(AllDeclared),
                m => m.Name.Contains(nameof(GetCallerMethodResolvesAsyncLocalFunction)) && m.Name.Contains(nameof(LocalFunctionAsync)));
            Assert.Equal(expected, method);
        }

        [Fact]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0039")]
        public async Task GetCallerMethodKeepsMoveNextForAsyncLambda()
        {
            // 元のメソッドはクロージャーの型にあり読み飛ばす対象のため、外側のメソッド名を型名に含む MoveNext を返す。
            Func<Task<MethodBase?>> lambdaAsync = async () =>
            {
                await Task.Delay(1).ConfigureAwait(false);
                return CallerMethodResolver.GetCallerMethod(0, AsyncResolutionContext);
            };
            var method = await lambdaAsync();
            Assert.Equal("MoveNext", method?.Name);
            Assert.Contains(nameof(GetCallerMethodKeepsMoveNextForAsyncLambda), method?.DeclaringType?.FullName);
        }

#if NET
        // collectible な AssemblyLoadContext に読み込んだこのアセンブリから呼び出す。
        // 結果の MethodBase を持ち続けるとアンロードできないため、名前だけを返す。
        private static class UnloadableAsyncCaller
        {
            public static async Task<string?> GetCallerMethodNameAsync(TracingContext context)
            {
                var name = CallerMethodResolver.GetCallerMethod(0, context)?.Name;
                await Task.CompletedTask;
                return name;
            }
        }

        [Fact]
        public void GetCallerMethodDoesNotPreventAssemblyUnloading()
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference ResolveInCollectibleContext()
            {
                var loadContext = new AssemblyLoadContext(nameof(GetCallerMethodDoesNotPreventAssemblyUnloading), isCollectible: true);
                var assembly = loadContext.LoadFromAssemblyPath(typeof(DataAccessTraceTest).Assembly.Location);
                var method = assembly.GetType(typeof(UnloadableAsyncCaller).FullName!)!.GetMethod(nameof(UnloadableAsyncCaller.GetCallerMethodNameAsync))!;
                var task = (Task<string?>)method.Invoke(null, [AsyncResolutionContext])!;
                // 元の async メソッドに解決された (キャッシュに登録された) ことを確かめる。
                Assert.Equal(nameof(UnloadableAsyncCaller.GetCallerMethodNameAsync), task.Result);
                // 完全修飾名のキャッシュに登録しても、読み込んだアセンブリを解放できることを確認する。
                string fullName = DataAccessTraceHandler.GetFullMethodName(method);
                Assert.Equal($"{typeof(UnloadableAsyncCaller).FullName}.{nameof(UnloadableAsyncCaller.GetCallerMethodNameAsync)}", fullName);
                Assert.Same(fullName, DataAccessTraceHandler.GetFullMethodName(method));
                loadContext.Unload();
                return new WeakReference(loadContext);
            }

            var loadContextReference = ResolveInCollectibleContext();
            for (int i = 0; i < 10 && loadContextReference.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.False(loadContextReference.IsAlive);
        }
#endif
#else
        // net35 では async の解決に対応していないため、件数をそろえるための空のテストにする。
        [Fact]
        public void GetCallerMethodReturnsMoveNextWhenAsyncResolutionIsDisabled() { }

        [Fact]
        public void GetCallerMethodResolvesAsyncMethod() { }

        [Fact]
        public void GetCallerMethodResolvesAsyncOverloads() { }

        [Fact]
        public void GetCallerMethodResolvesGenericAsyncMethods() { }

        [Fact]
        public void GetCallerMethodResolvesAsyncIterator() { }

        [Fact]
        public void GetCallerMethodResolvesAsyncLocalFunction() { }

        [Fact]
        public void GetCallerMethodKeepsMoveNextForAsyncLambda() { }
#endif
    }
}
