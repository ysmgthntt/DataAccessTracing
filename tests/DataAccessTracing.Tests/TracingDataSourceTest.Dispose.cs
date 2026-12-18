#if LIBRARY_NET
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingDataSourceTest
    {
        [Fact]
        public async Task ProviderExceptionsAndCancellationPropagate()
        {
            var handler = new TestTraceHandler();
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            var error = new InvalidOperationException("source error");
            using var inner = new TestDataSource { Error = error };
            using var source = new TracingDataSource(inner, factory);
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => source.CreateConnection()));
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => source.OpenConnection()));
            Assert.Same(error, await Assert.ThrowsAsync<InvalidOperationException>(async () => await source.OpenConnectionAsync(TestContext.Current.CancellationToken)));
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => source.CreateCommand()));
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => source.CreateBatch()));
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await source.OpenConnectionAsync(cancellation.Token));
            Assert.Equal(cancellation.Token, inner.CancellationToken);
        }

        [Fact]
        public async Task InnerConnectionIsDisposedWhenWrappingFails()
        {
            var handler = new TestTraceHandler { ConnectionOpened = _ => throw new InvalidOperationException() };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            using var inner = new TestDataSource();
            using var source = new TracingDataSource(inner, factory);

            Assert.Throws<InvalidOperationException>(() => source.OpenConnection());
            Assert.True(inner.LastConnection!.IsDisposed);

            await Assert.ThrowsAsync<InvalidOperationException>(async () => await source.OpenConnectionAsync(TestContext.Current.CancellationToken));
            Assert.True(inner.LastConnection!.IsDisposed);
        }

        [Fact]
        public async Task HandlerExceptionIsKeptWhenInnerConnectionDisposeThrows()
        {
            var handlerError = new InvalidOperationException("handler failure");
            var handler = new TestTraceHandler { ConnectionOpened = _ => throw handlerError };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            using var inner = new TestDataSource { ConnectionDisposeException = new NotSupportedException("dispose failure") };
            using var source = new TracingDataSource(inner, factory);

            // 破棄時の例外は無視され、きっかけとなったハンドラーの例外が throw される。
            Assert.Same(handlerError, Assert.Throws<InvalidOperationException>(() => source.OpenConnection()));
            Assert.True(inner.LastConnection!.IsDisposed);

            Assert.Same(handlerError, await Assert.ThrowsAsync<InvalidOperationException>(async () => await source.OpenConnectionAsync(TestContext.Current.CancellationToken)));
            Assert.True(inner.LastConnection!.IsDisposed);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task DisposeForwardsWithoutReportingDataSourceUnused(bool asyncDispose, bool used)
        {
            var unused = new List<DbObjectInfo>();
            var handler = new TestTraceHandler { UnusedObjectDetected = info => unused.Add(info) };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            using var inner = new TestDataSource();
            var source = new TracingDataSource(inner, factory);
            if (used)
            {
                using var connection = source.CreateConnection();
            }
            if (asyncDispose)
                await source.DisposeAsync();
            else
                source.Dispose();
            Assert.Equal(asyncDispose ? 1 : 0, inner.DisposeAsyncCount);
            Assert.Equal(asyncDispose ? 0 : 1, inner.DisposeCount);
            Assert.DoesNotContain(unused, info => info.Kind == DbObjectKind.DataSource);
        }
    }
}
#endif
