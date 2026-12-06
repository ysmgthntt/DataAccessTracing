using System.Data.Common;
using System.Reflection;
using DataAccessTracing;
using DataAccessTracing.Diagnostics;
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
        internal static TracingContext DefaultPrefixesContext { get; } = new(new EmptyTraceHandler(), false);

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
            var isReplaced = DataAccessTrace.IsReplaced;
            var originalPrefixes = DataAccessTrace.StackTraceExcludedNamespacePrefixes;
            var originalSpecified = DataAccessTrace.DefaultOptions.StackTraceExcludedNamespacePrefixesSpecified;
            DataAccessTrace.IsReplaced = false;
            try
            {
                // オプションなしで作成したコンテキストは、作成時の DefaultOptions の値を使う。
                var handler = new EmptyTraceHandler();
                var initialContext = new TracingContextStore(handler).Current;
                Assert.True(initialContext.UseDefaultStackTracePrefixes);
                Assert.Null(initialContext.StackTraceExcludedNamespacePrefixes);

                StackTraceExcludedNamespacePrefixes2();
                // StackTraceExcludedNamespacePrefixes2 で変更した値は、Specified も含めて元に戻る。
                Assert.Equal(originalSpecified, DataAccessTrace.DefaultOptions.StackTraceExcludedNamespacePrefixesSpecified);
                Assert.True(new TracingContextStore(handler).Current.UseDefaultStackTracePrefixes);

                DataAccessTrace.StackTraceExcludedNamespacePrefixes = [nameof(DataAccessTracing), "Tests"];
                var context = new TracingContextStore(handler).Current;
                Assert.False(context.UseDefaultStackTracePrefixes);
                // DefaultOptions が設定時にコピーした配列をそのまま参照し、作成時にコピーしない。
                Assert.Same(DataAccessTrace.DefaultOptions.DefaultNamespacePrefixes, context.StackTraceExcludedNamespacePrefixes);
                // DefaultOptions から引き継いだプレフィックスを変更していないオプションも、同じ配列を参照する。
                var inheritedOptions = new DataAccessTracingOptions { TraceHandler = handler };
                var inheritedContext = new TracingContextStore(handler, inheritedOptions).Current;
                Assert.False(inheritedContext.UseDefaultStackTracePrefixes);
                Assert.Same(DataAccessTrace.DefaultOptions.DefaultNamespacePrefixes, inheritedContext.StackTraceExcludedNamespacePrefixes);
                inheritedOptions.StackTraceExcludedNamespacePrefixes = inheritedOptions.StackTraceExcludedNamespacePrefixes;
                Assert.Same(DataAccessTrace.DefaultOptions.DefaultNamespacePrefixes, new TracingContextStore(handler, inheritedOptions).Current.StackTraceExcludedNamespacePrefixes);
                // 同じ内容でも設定し直した場合は、作成時にコピーする。
                inheritedOptions.StackTraceExcludedNamespacePrefixes = inheritedOptions.StackTraceExcludedNamespacePrefixes!.ToList();
                var copiedContext = new TracingContextStore(handler, inheritedOptions).Current;
                Assert.NotSame(DataAccessTrace.DefaultOptions.DefaultNamespacePrefixes, copiedContext.StackTraceExcludedNamespacePrefixes);
                Assert.Equal(DataAccessTrace.DefaultOptions.DefaultNamespacePrefixes, copiedContext.StackTraceExcludedNamespacePrefixes);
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
                Assert.False(emptyContext.UseDefaultStackTracePrefixes);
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
                RestorePrefixes(originalPrefixes, originalSpecified);
                DataAccessTrace.IsReplaced = isReplaced;
            }

            // 同じプロセスで再実行しても初期状態の確認が成り立つよう、Specified も含めて元に戻っていることを確認する。
            Assert.Equal(originalSpecified, DataAccessTrace.DefaultOptions.StackTraceExcludedNamespacePrefixesSpecified);
        }

        // setter で設定し直すと Specified が true になるため、元が初期値の場合は初期状態に戻す。
        private static void RestorePrefixes(IEnumerable<string> originalPrefixes, bool originalSpecified)
        {
            if (originalSpecified)
                DataAccessTrace.StackTraceExcludedNamespacePrefixes = originalPrefixes;
            else
                DataAccessTrace.DefaultOptions.ResetStackTraceExcludedNamespacePrefixes();
        }

        private void StackTraceExcludedNamespacePrefixes2()
        {
            var handler = new EmptyTraceHandler();
            var options = new DataAccessTracingOptions { TraceHandler = handler };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            var context = factory.ContextStore.Current;
            Assert.True(context.UseDefaultStackTracePrefixes);
            Assert.Null(context.StackTraceExcludedNamespacePrefixes);
            Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(context)?.Name);
            using (var connection = System.Tests.DataAccessTraceTestInSystemNamespace.CreateConnection(factory))
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), ((TracingConnection)connection).Info.CreationMethod?.Name);
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.True(factory.ContextStore.Current.UseDefaultStackTracePrefixes);

            var explicitOptions = new DataAccessTracingOptions { TraceHandler = handler };
            // DefaultOptions が初期値の場合、getter の値を設定し直すと内部の配列ではなく getter の値 ("System.", "Microsoft.") が使われる。
            explicitOptions.StackTraceExcludedNamespacePrefixes = explicitOptions.StackTraceExcludedNamespacePrefixes;
            var explicitFactory = new TracingProviderFactory(TestProviderFactory.Instance, explicitOptions);
            Assert.False(explicitFactory.ContextStore.Current.UseDefaultStackTracePrefixes);
            Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(explicitFactory.ContextStore.Current)?.Name);
            var emptyFactory = new TracingProviderFactory(TestProviderFactory.Instance, new DataAccessTracingOptions { TraceHandler = handler, StackTraceExcludedNamespacePrefixes = [] });
            Assert.False(emptyFactory.ContextStore.Current.UseDefaultStackTracePrefixes);
            Assert.Equal("GetCallerMethodInSystem", System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(emptyFactory.ContextStore.Current)?.Name);

#if NET
            using (var inner = new TestDataSource())
            using (var source = new TracingDataSource(inner, options))
            using (var command = source.CreateCommand("SELECT 1"))
                Assert.True(command.GetPrivateFieldValue<TracingContext>("_context")!.UseDefaultStackTracePrefixes);
#endif

            var originalPrefixes = DataAccessTrace.StackTraceExcludedNamespacePrefixes;
            var originalSpecified = DataAccessTrace.DefaultOptions.StackTraceExcludedNamespacePrefixesSpecified;
            try
            {
                DataAccessTrace.StackTraceExcludedNamespacePrefixes = [nameof(DataAccessTracing), "Tests"];
                var laterFactory = new TracingProviderFactory(TestProviderFactory.Instance, options);
                Assert.True(laterFactory.ContextStore.Current.UseDefaultStackTracePrefixes);
                Assert.Null(laterFactory.ContextStore.Current.StackTraceExcludedNamespacePrefixes);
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
                Assert.False(sameReferenceFactory.ContextStore.Current.UseDefaultStackTracePrefixes);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(sameReferenceFactory.ContextStore.Current)?.Name);
                Assert.Equal("GetCallerMethodInMicrosoft", Microsoft.Tests.DataAccessTraceTestInMicrosoftNamespace.GetCallerMethod(sameReferenceFactory.ContextStore.Current)?.Name);
                DataAccessTrace.StackTraceExcludedNamespacePrefixes = [];
                var emptyDefaultFactory = new TracingProviderFactory(TestProviderFactory.Instance, new DataAccessTracingOptions { TraceHandler = handler });
                Assert.False(emptyDefaultFactory.ContextStore.Current.UseDefaultStackTracePrefixes);
                Assert.Equal("GetCallerMethodInSystem", System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(emptyDefaultFactory.ContextStore.Current)?.Name);
                var customFactory = new TracingProviderFactory(TestProviderFactory.Instance, customOptions);
                var customContext = customFactory.ContextStore.Current;
                Assert.False(customContext.UseDefaultStackTracePrefixes);
                customPrefixes.Clear();
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(customContext)?.Name);
                Assert.Equal("GetCallerMethodInMicrosoft", Microsoft.Tests.DataAccessTraceTestInMicrosoftNamespace.GetCallerMethod(customContext)?.Name);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), System.Tests.DataAccessTraceTestInSystemNamespace.GetCallerMethod(context)?.Name);
                Assert.Equal(nameof(StackTraceExcludedNamespacePrefixes2), Microsoft.Tests.DataAccessTraceTestInMicrosoftNamespace.GetCallerMethod(context)?.Name);
            }
            finally
            {
                RestorePrefixes(originalPrefixes, originalSpecified);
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
            => DataAccessTrace.GetCallerMethod(0, DataAccessTracing.Tests.StackTraceExcludedNamespacePrefixesTest.DefaultPrefixesContext);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
        private static MethodBase? GetCallerMethodInSystem(TracingContext context)
            => DataAccessTrace.GetCallerMethod(0, context);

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
            => DataAccessTrace.GetCallerMethod(0, DataAccessTracing.Tests.StackTraceExcludedNamespacePrefixesTest.DefaultPrefixesContext);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
        private static MethodBase? GetCallerMethodInMicrosoft(TracingContext context)
            => DataAccessTrace.GetCallerMethod(0, context);

        public static MethodBase? GetCallerMethod()
            => GetCallerMethodInMicrosoft();

        public static MethodBase? GetCallerMethod(TracingContext context)
            => GetCallerMethodInMicrosoft(context);
    }
}
