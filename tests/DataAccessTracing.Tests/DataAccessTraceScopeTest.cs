using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Tests
{
    public class DataAccessTraceScopeTest
    {
        // DataAccessTraceScope.Resolver はグローバルな設定のため、テストごとに設定し直すと並列実行中の他のテストと干渉する。
        // そこで、スレッドごとの値を返す Resolver を一度だけ設定し、各テストは自分のスレッドの値だけを変える (既定は null のため、他のテストには影響しない)。
        private static class ThreadScopeResolver
        {
            [ThreadStatic]
            private static DataAccessTraceScope? s_scope;

            static ThreadScopeResolver() => DataAccessTraceScope.Resolver = () => s_scope;

            public static void Run(DataAccessTraceScope? scope, Action action)
            {
                s_scope = scope;
                try
                {
                    action();
                }
                finally
                {
                    s_scope = null;
                }
            }
        }

        [Fact]
        public void CurrentIsNullWithoutScope()
        {
            Assert.Null(DataAccessTraceScope.Current);
        }

        [Fact]
        public void BeginScopeTest()
        {
            var scope = DataAccessTrace.BeginScope("Request");
            Assert.Same(scope, DataAccessTraceScope.Current);
            Assert.Equal("Request", scope.Name);
            Assert.Null(scope.Parent);
            Assert.False(scope.IsDisposed);

            scope.Dispose();
            Assert.True(scope.IsDisposed);
            Assert.Null(DataAccessTraceScope.Current);
        }

        [Fact]
        public void NameIsOptional()
        {
            using var scope = DataAccessTrace.BeginScope();
            Assert.Null(scope.Name);
        }

        [Fact]
        public void NestedScopeTest()
        {
            using var outer = DataAccessTrace.BeginScope("Outer");
            using (var inner = DataAccessTrace.BeginScope("Inner"))
            {
                Assert.Same(inner, DataAccessTraceScope.Current);
                Assert.Same(outer, inner.Parent);
                Assert.NotEqual(outer.Id, inner.Id);
                Assert.Equal("Outer", outer.Name);
                Assert.Equal("Inner", inner.Name);
            }
            Assert.Same(outer, DataAccessTraceScope.Current);
            Assert.False(outer.IsDisposed);
        }

        // 現在のスコープを戻さずに終わるテストを、テストのスレッドに影響させずに実行する。
        // 新しいスレッドでの変更は呼び出し元に戻らない (AsyncLocal・論理 CallContext・ThreadStatic のいずれでも)。
        private static void RunInNewThread(Action action)
        {
            Exception? exception = null;
            var thread = new Thread(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    exception = ex;
                }
            });
            thread.Start();
            thread.Join();
            if (exception is not null)
                throw exception;
        }

        [Fact]
        public void OuterScopeDisposedFirst()
        {
            // 破棄済みの外側が現在のスコープとして残るため、別のスレッドで実行する。
            RunInNewThread(() =>
            {
                var outer = DataAccessTrace.BeginScope("Outer");
                var inner = DataAccessTrace.BeginScope("Inner");

                // 現在のスコープは内側のため、外側を破棄しても変わらない。
                outer.Dispose();
                Assert.Same(inner, DataAccessTraceScope.Current);

                // 破棄済みでも親に戻す (破棄済みのスコープは数えない扱いになる)。
                inner.Dispose();
                Assert.Same(outer, DataAccessTraceScope.Current);
                Assert.True(outer.IsDisposed);
            });
        }

        [Fact]
#if NET35
        public void NewThreadDoesNotInheritScope()
        {
            using var outer = DataAccessTrace.BeginScope("Outer");
            RunInNewThread(() =>
            {
                // net35 では async がないため、スコープはスレッドごと。
                Assert.Null(DataAccessTraceScope.Current);
                using var inner = DataAccessTrace.BeginScope("Inner");
                Assert.Null(inner.Parent);
                Assert.Same(inner, DataAccessTraceScope.Current);
            });
            Assert.Same(outer, DataAccessTraceScope.Current);
        }
#else
        // net35 以外では新しいスレッドにも ExecutionContext が流れるため、ChildFlowScopeDoesNotAffectParent で確認する。
        public void NewThreadDoesNotInheritScope() { }
#endif

        [Fact]
        public void DisposeTwice()
        {
            using var outer = DataAccessTrace.BeginScope("Outer");
            var inner = DataAccessTrace.BeginScope("Inner");

            inner.Dispose();
            inner.Dispose();
            Assert.True(inner.IsDisposed);
            Assert.Same(outer, DataAccessTraceScope.Current);
        }

        [Fact]
        public void CreateDoesNotChangeCurrent()
        {
            using var created = DataAccessTraceScope.Create("Created");
            Assert.Equal("Created", created.Name);
            Assert.Null(created.Parent);
            Assert.Null(DataAccessTraceScope.Current);

            using var scope = DataAccessTrace.BeginScope();
            var createdInScope = DataAccessTraceScope.Create();
            Assert.Null(createdInScope.Parent);
            Assert.Same(scope, DataAccessTraceScope.Current);

            createdInScope.Dispose();
            Assert.True(createdInScope.IsDisposed);
            Assert.Same(scope, DataAccessTraceScope.Current);
        }

        [Fact]
        public void ResolverIsUsedWithoutScope()
        {
            var created = DataAccessTraceScope.Create();
            ThreadScopeResolver.Run(created, () => Assert.Same(created, DataAccessTraceScope.Current));
        }

        [Fact]
        public void ScopeTakesPrecedenceOverResolver()
        {
            var created = DataAccessTraceScope.Create();
            ThreadScopeResolver.Run(created, () =>
            {
                using (var scope = DataAccessTrace.BeginScope())
                {
                    Assert.Same(scope, DataAccessTraceScope.Current);
                }
                Assert.Same(created, DataAccessTraceScope.Current);
            });
        }

        [Fact]
        public void ResolverReturnsNull()
        {
            ThreadScopeResolver.Run(null, () => Assert.Null(DataAccessTraceScope.Current));
        }

        [Fact]
#if !NET35
        public async Task FlowsAcrossAwait()
        {
            using (var scope = DataAccessTrace.BeginScope())
            {
                await Task.Yield();
                Assert.Same(scope, DataAccessTraceScope.Current);
                await Task.Run(() => { }, TestContext.Current.CancellationToken);
                Assert.Same(scope, DataAccessTraceScope.Current);
            }
            Assert.Null(DataAccessTraceScope.Current);
        }
#else
        public void FlowsAcrossAwait() { }
#endif

        [Fact]
#if !NET35
        public async Task ScopeBegunInAsyncMethodDoesNotLeakToCaller()
        {
            static async Task BeginWithoutDisposeAsync()
            {
                await Task.Yield();
                _ = DataAccessTrace.BeginScope();
            }

            await BeginWithoutDisposeAsync();
            Assert.Null(DataAccessTraceScope.Current);
        }
#else
        public void ScopeBegunInAsyncMethodDoesNotLeakToCaller() { }
#endif

        [Fact]
#if !NET35
        public async Task FlowsToChildTasks()
        {
            using var scope = DataAccessTrace.BeginScope();
            var results = await Task.WhenAll(
                Task.Run(() => DataAccessTraceScope.Current, TestContext.Current.CancellationToken),
                Task.Run(async () =>
                {
                    await Task.Yield();
                    return DataAccessTraceScope.Current;
                }, TestContext.Current.CancellationToken));
            Assert.All(results, result => Assert.Same(scope, result));
        }
#else
        public void FlowsToChildTasks() { }
#endif

        [Fact]
#if !NET35
        public async Task DoesNotFlowToSiblingTask()
        {
            var scopeBegun = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sibling = Task.Run(async () =>
            {
                await scopeBegun.Task;
                return DataAccessTraceScope.Current;
            }, TestContext.Current.CancellationToken);

            using (DataAccessTrace.BeginScope())
            {
                scopeBegun.SetResult(true);
                Assert.Null(await sibling);
            }
        }
#else
        public void DoesNotFlowToSiblingTask() { }
#endif

        [Fact]
#if !NET35
        public async Task DisposedScopeRemainsCurrentInStartedTask()
        {
            var scopeDisposed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var scope = DataAccessTrace.BeginScope();
            var task = Task.Run(async () =>
            {
                await scopeDisposed.Task;
                var current = DataAccessTraceScope.Current;

                // 入れ子のスコープを終えた後も、Resolver や null ではなく破棄済みのスコープに戻る。
                // Resolver に誤って戻った場合に分かるよう、Resolver は null 以外を返すようにする。
                DataAccessTraceScope? afterNested = null;
                using var resolved = DataAccessTraceScope.Create("Resolved");
                ThreadScopeResolver.Run(resolved, () =>
                {
                    using (DataAccessTrace.BeginScope("Nested"))
                    {
                    }
                    afterNested = DataAccessTraceScope.Current;
                });
                return (Current: current, AfterNested: afterNested);
            }, TestContext.Current.CancellationToken);
            scope.Dispose();
            Assert.Null(DataAccessTraceScope.Current);

            // スコープ内で始めた処理には、破棄後も同じスコープが現在のスコープとして見える (Resolver や null にはならない)。
            scopeDisposed.SetResult(true);
            var (current, afterNested) = await task;
            Assert.Same(scope, current);
            Assert.Same(scope, afterNested);
            Assert.True(scope.IsDisposed);
        }
#else
        public void DisposedScopeRemainsCurrentInStartedTask() { }
#endif

        [Fact]
#if !NET35
        public async Task ChildFlowScopeDoesNotAffectParent()
        {
            var childScopeBegun = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseChild = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var outer = DataAccessTrace.BeginScope("Outer");
            var child = Task.Run(async () =>
            {
                var inner = DataAccessTrace.BeginScope("Inner");
                childScopeBegun.SetResult(true);
                await releaseChild.Task;
                var currentInChild = DataAccessTraceScope.Current;
                inner.Dispose();
                return (Inner: inner, CurrentInChild: currentInChild, AfterDispose: DataAccessTraceScope.Current);
            }, TestContext.Current.CancellationToken);

            // 子の流れで始めたスコープが開いている間も、親の流れの現在のスコープは変わらない。
            await childScopeBegun.Task;
            try
            {
                Assert.Same(outer, DataAccessTraceScope.Current);
            }
            finally
            {
                releaseChild.SetResult(true);
            }

            var (inner, currentInChild, afterDispose) = await child;
            Assert.Same(outer, inner.Parent);
            Assert.Same(inner, currentInChild);
            Assert.Same(outer, afterDispose);
            Assert.Same(outer, DataAccessTraceScope.Current);
        }
#else
        public void ChildFlowScopeDoesNotAffectParent() { }
#endif
    }
}
