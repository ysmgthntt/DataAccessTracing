using System.Data.Common;
using System.Reflection;
using DataAccessTracing;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Internal;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    // グローバルの StackTraceExcludedNamespacePrefixes を変更するため、呼び出し元を確認する他のテストクラスが終わった後に実行する。
    // このクラス自体は CallerMethodFixture の対象にしない。
#if !NET35
    // 並列化しないコレクションは、並列実行されるテストがすべて終わった後に単独で実行される。
    [CollectionDefinition(nameof(StackTraceExcludedNamespacePrefixesTest), DisableParallelization = true)]
    public class StackTraceExcludedNamespacePrefixesCollection { }

    [Collection(nameof(StackTraceExcludedNamespacePrefixesTest))]
#endif
    public class StackTraceExcludedNamespacePrefixesTest
    {
        private sealed class EmptyTraceHandler : DataAccessTraceHandler { }

        // 既定のプレフィックス ("System.", "Microsoft.") で判定するコンテキスト。
        internal static TracingContext DefaultPrefixesContext { get; } = new(new EmptyTraceHandler(), isParameterValidationEnabled: false);

        [Fact]
        public void StackTraceExcludedNamespacePrefixes()
        {
            MethodBase? callerMethod;
            callerMethod = System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod();
            Assert.Equal(nameof(StackTraceExcludedNamespacePrefixesTest), callerMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes), callerMethod?.Name);
            callerMethod = Microsoft.Tests.DataAccessTraceTestInMicrosoftNamespace.GetCallerMethod();
            Assert.Equal(nameof(StackTraceExcludedNamespacePrefixesTest), callerMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes), callerMethod?.Name);

            // 呼び出し元を確認する他のテストクラス (CallerMethodFixture の対象) がすべて終わるまで待つ。
            // 上記のコレクションにより通常は終わっているが、念のため確認する。
            Thread.Sleep(500);
            if (!CallerMethodFixture.Finished.WaitOne(5000))
                Assert.Fail();

            // 置換後は DefaultOptions を変更できないため、一時的に置換前の状態に戻す。
            // 置換テストを含む DataAccessTraceTest も CallerMethodFixture の対象のため、置換テストと競合することはない。
            var isReplaced = TestHelper.IsDbProviderFactoriesReplaced;
            var originalPrefixes = DataAccessTrace.StackTraceExcludedNamespacePrefixes;
            TestHelper.IsDbProviderFactoriesReplaced = false;
            try
            {
                // オプションなしで作成したコンテキストは、作成時の DefaultOptions の値を使う。
                var handler = new EmptyTraceHandler();
                var initialContext = new TracingContextStore(handler).Current;
                Assert.Same(TestHelper.GetDefaultOptionsNamespacePrefixes(), initialContext.StackTraceExcludedNamespacePrefixes);

                StackTraceExcludedNamespacePrefixes2();
                // StackTraceExcludedNamespacePrefixes2 で変更した値は元に戻る。
                Assert.Equal(originalPrefixes, DataAccessTrace.StackTraceExcludedNamespacePrefixes);
                Assert.Equal(originalPrefixes, new TracingContextStore(handler).Current.StackTraceExcludedNamespacePrefixes);

                DataAccessTrace.StackTraceExcludedNamespacePrefixes = [nameof(DataAccessTracing), "Tests"];
                var context = new TracingContextStore(handler).Current;
                // DefaultOptions が設定時にコピーした配列をそのまま参照し、作成時にコピーしない。
                Assert.Same(TestHelper.GetDefaultOptionsNamespacePrefixes(), context.StackTraceExcludedNamespacePrefixes);
                // DefaultOptions から引き継いだプレフィックスを変更していないオプションも、同じ配列を参照する。
                var inheritedOptions = new DataAccessTracingOptions { TraceHandler = handler };
                var inheritedContext = new TracingContextStore(handler, inheritedOptions).Current;
                Assert.Same(TestHelper.GetDefaultOptionsNamespacePrefixes(), inheritedContext.StackTraceExcludedNamespacePrefixes);
                inheritedOptions.StackTraceExcludedNamespacePrefixes = inheritedOptions.StackTraceExcludedNamespacePrefixes;
                Assert.Same(TestHelper.GetDefaultOptionsNamespacePrefixes(), new TracingContextStore(handler, inheritedOptions).Current.StackTraceExcludedNamespacePrefixes);
                // 同じ内容でも設定し直した場合は、作成時にコピーする。
                inheritedOptions.StackTraceExcludedNamespacePrefixes = inheritedOptions.StackTraceExcludedNamespacePrefixes!.ToList();
                var copiedContext = new TracingContextStore(handler, inheritedOptions).Current;
                Assert.NotSame(TestHelper.GetDefaultOptionsNamespacePrefixes(), copiedContext.StackTraceExcludedNamespacePrefixes);
                Assert.Equal(TestHelper.GetDefaultOptionsNamespacePrefixes(), copiedContext.StackTraceExcludedNamespacePrefixes);
                callerMethod = System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(context);
                Assert.Equal("DataAccessTraceTestInSystemNamespace", callerMethod?.DeclaringType?.Name);
                Assert.Equal("GetCallerMethodInSystem", callerMethod?.Name);
                callerMethod = Microsoft.Tests.DataAccessTraceTestInMicrosoftNamespace.GetCallerMethod(context);
                Assert.Equal("DataAccessTraceTestInMicrosoftNamespace", callerMethod?.DeclaringType?.Name);
                Assert.Equal("GetCallerMethodInMicrosoft", callerMethod?.Name);
                // 作成済みのコンテキストには、作成後の変更は反映されない。
                callerMethod = System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(initialContext);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixesTest), callerMethod?.DeclaringType?.Name);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes), callerMethod?.Name);

                DataAccessTrace.StackTraceExcludedNamespacePrefixes = [];
                var emptyContext = new TracingContextStore(handler).Current;
                Assert.Empty(emptyContext.StackTraceExcludedNamespacePrefixes!);
                callerMethod = System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(emptyContext);
                Assert.Equal("DataAccessTraceTestInSystemNamespace", callerMethod?.DeclaringType?.Name);
                Assert.Equal("GetCallerMethodInSystem", callerMethod?.Name);
                callerMethod = Microsoft.Tests.DataAccessTraceTestInMicrosoftNamespace.GetCallerMethod(emptyContext);
                Assert.Equal("DataAccessTraceTestInMicrosoftNamespace", callerMethod?.DeclaringType?.Name);
                Assert.Equal("GetCallerMethodInMicrosoft", callerMethod?.Name);
                // 先に作成したコンテキストは作成時の値のまま。
                callerMethod = System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(context);
                Assert.Equal("GetCallerMethodInSystem", callerMethod?.Name);

                DataAccessTrace.StackTraceExcludedNamespacePrefixes = ["Tests", "System."];
                var customContext = new TracingContextStore(handler).Current;
                callerMethod = System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(customContext);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixesTest), callerMethod?.DeclaringType?.Name);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes), callerMethod?.Name);
                callerMethod = Microsoft.Tests.DataAccessTraceTestInMicrosoftNamespace.GetCallerMethod(customContext);
                Assert.Equal("DataAccessTraceTestInMicrosoftNamespace", callerMethod?.DeclaringType?.Name);
                Assert.Equal("GetCallerMethodInMicrosoft", callerMethod?.Name);
            }
            finally
            {
                DataAccessTrace.StackTraceExcludedNamespacePrefixes = originalPrefixes;
                TestHelper.IsDbProviderFactoriesReplaced = isReplaced;
            }

            // 同じプロセスで再実行しても初期状態の確認が成り立つよう、元に戻っていることを確認する。
            Assert.Equal(originalPrefixes, DataAccessTrace.StackTraceExcludedNamespacePrefixes);
        }

        private void StackTraceExcludedNamespacePrefixes2()
        {
            var handler = new EmptyTraceHandler();
            var options = new DataAccessTracingOptions { TraceHandler = handler };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            var context = factory.ContextStore.Current;
            Assert.Same(TestHelper.GetDefaultOptionsNamespacePrefixes(), context.StackTraceExcludedNamespacePrefixes);
            Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(context)?.Name);
            using (var connection = System.Tests.DataAccessTraceTestInSystemNamespace.CreateConnection(factory))
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), ((TracingConnection)connection).Info.CreationMethod?.Name);
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.Same(context.StackTraceExcludedNamespacePrefixes, factory.ContextStore.Current.StackTraceExcludedNamespacePrefixes);

            var explicitOptions = new DataAccessTracingOptions { TraceHandler = handler };
            // getter の値を設定し直しても参照が同じため、DefaultOptions が保持する配列をそのまま使う。
            explicitOptions.StackTraceExcludedNamespacePrefixes = explicitOptions.StackTraceExcludedNamespacePrefixes;
            var explicitFactory = new TracingProviderFactory(TestProviderFactory.Instance, explicitOptions);
            Assert.Same(TestHelper.GetDefaultOptionsNamespacePrefixes(), explicitFactory.ContextStore.Current.StackTraceExcludedNamespacePrefixes);
            Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(explicitFactory.ContextStore.Current)?.Name);
            var emptyFactory = new TracingProviderFactory(TestProviderFactory.Instance, new DataAccessTracingOptions { TraceHandler = handler, StackTraceExcludedNamespacePrefixes = [] });
            Assert.Empty(emptyFactory.ContextStore.Current.StackTraceExcludedNamespacePrefixes);
            Assert.Equal("GetCallerMethodInSystem", System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(emptyFactory.ContextStore.Current)?.Name);

#if LIBRARY_NET
            using (var inner = new TestDataSource())
            using (var source = new TracingDataSource(inner, options))
            using (var command = source.CreateCommand("SELECT 1"))
                Assert.Same(TestHelper.GetDefaultOptionsNamespacePrefixes(), command.GetPrivateFieldValue<TracingContext>("_context")!.StackTraceExcludedNamespacePrefixes);
#endif

            var originalPrefixes = DataAccessTrace.StackTraceExcludedNamespacePrefixes;
            try
            {
                DataAccessTrace.StackTraceExcludedNamespacePrefixes = [nameof(DataAccessTracing), "Tests"];
                var laterFactory = new TracingProviderFactory(TestProviderFactory.Instance, options);
                // 作成済みのオプションは、作成後に DefaultOptions を変更しても作成時のプレフィックスのまま。
                Assert.Same(context.StackTraceExcludedNamespacePrefixes, laterFactory.ContextStore.Current.StackTraceExcludedNamespacePrefixes);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(laterFactory.ContextStore.Current)?.Name);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), Microsoft.Tests.DataAccessTraceTestInMicrosoftNamespace.GetCallerMethod(laterFactory.ContextStore.Current)?.Name);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(context)?.Name);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(factory.ContextStore.Current)?.Name);

                var customPrefixes = new List<string> { "System." };
                DataAccessTrace.StackTraceExcludedNamespacePrefixes = customPrefixes;
                // DefaultOptions は設定時にコピーするため、設定後に元のコレクションを変更しても影響しない。
                Assert.NotSame(customPrefixes, DataAccessTrace.StackTraceExcludedNamespacePrefixes);
                customPrefixes.Add("Microsoft.");
                Assert.Equal(new[] { "System." }, DataAccessTrace.StackTraceExcludedNamespacePrefixes);
                // null や null を含む値は設定時に例外となり、値は変わらない。
                var currentPrefixes = DataAccessTrace.StackTraceExcludedNamespacePrefixes;
                Assert.Throws<ArgumentNullException>("value", () => DataAccessTrace.StackTraceExcludedNamespacePrefixes = null!);
                Assert.Throws<ArgumentException>("value", () => DataAccessTrace.StackTraceExcludedNamespacePrefixes = new string[] { "Tests", null! });
                Assert.Same(currentPrefixes, DataAccessTrace.StackTraceExcludedNamespacePrefixes);
                var customOptions = new DataAccessTracingOptions { TraceHandler = handler };
                var sameReferenceFactory = new TracingProviderFactory(TestProviderFactory.Instance, customOptions);
                Assert.Same(TestHelper.GetDefaultOptionsNamespacePrefixes(), sameReferenceFactory.ContextStore.Current.StackTraceExcludedNamespacePrefixes);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(sameReferenceFactory.ContextStore.Current)?.Name);
                Assert.Equal("GetCallerMethodInMicrosoft", Microsoft.Tests.DataAccessTraceTestInMicrosoftNamespace.GetCallerMethod(sameReferenceFactory.ContextStore.Current)?.Name);
                DataAccessTrace.StackTraceExcludedNamespacePrefixes = [];
                var emptyDefaultFactory = new TracingProviderFactory(TestProviderFactory.Instance, new DataAccessTracingOptions { TraceHandler = handler });
                Assert.Empty(emptyDefaultFactory.ContextStore.Current.StackTraceExcludedNamespacePrefixes);
                Assert.Equal("GetCallerMethodInSystem", System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(emptyDefaultFactory.ContextStore.Current)?.Name);
                var customFactory = new TracingProviderFactory(TestProviderFactory.Instance, customOptions);
                var customContext = customFactory.ContextStore.Current;
                Assert.Equal(new[] { "System." }, customContext.StackTraceExcludedNamespacePrefixes);
                customPrefixes.Clear();
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(customContext)?.Name);
                Assert.Equal("GetCallerMethodInMicrosoft", Microsoft.Tests.DataAccessTraceTestInMicrosoftNamespace.GetCallerMethod(customContext)?.Name);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(context)?.Name);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), Microsoft.Tests.DataAccessTraceTestInMicrosoftNamespace.GetCallerMethod(context)?.Name);
            }
            finally
            {
                DataAccessTrace.StackTraceExcludedNamespacePrefixes = originalPrefixes;
            }
        }
    }
}
#pragma warning disable IDE0130
namespace System.Tests
{
    internal static class DataAccessTraceTestInSystemNamespace
    {
        // Release ビルドでインライン化や末尾呼び出しの最適化によりフレームが消えないようにする。
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
        private static MethodBase? GetCallerMethodInSystem()
            => CallerMethodResolver.GetCallerMethod(0, DataAccessTracing.Tests.StackTraceExcludedNamespacePrefixesTest.DefaultPrefixesContext);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
        private static MethodBase? GetCallerMethodInSystem(TracingContext context)
            => CallerMethodResolver.GetCallerMethod(0, context);

        public static MethodBase? GetCallerMethod()
            => GetCallerMethodInSystem();

        public static MethodBase? GetCallerMethod(TracingContext context)
            => GetCallerMethodInSystem(context);

        public static DbConnection CreateConnection(TracingProviderFactory factory)
            => factory.CreateConnection()!;
    }
}
namespace Microsoft.Tests
{
    internal static class DataAccessTraceTestInMicrosoftNamespace
    {
        // Release ビルドでインライン化や末尾呼び出しの最適化によりフレームが消えないようにする。
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
        private static MethodBase? GetCallerMethodInMicrosoft()
            => CallerMethodResolver.GetCallerMethod(0, DataAccessTracing.Tests.StackTraceExcludedNamespacePrefixesTest.DefaultPrefixesContext);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
        private static MethodBase? GetCallerMethodInMicrosoft(TracingContext context)
            => CallerMethodResolver.GetCallerMethod(0, context);

        public static MethodBase? GetCallerMethod()
            => GetCallerMethodInMicrosoft();

        public static MethodBase? GetCallerMethod(TracingContext context)
            => GetCallerMethodInMicrosoft(context);
    }
}
