using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingDataAdapterTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
    {
        // 実行の通知の種類を記録する。アダプターとコマンドで別のハンドラーを使うテストで、どちらに届いたかを確かめる。
        private static TestTraceHandler CreateRecordingHandler(List<string> events) => new()
        {
            CommandExecuting = _ => events.Add("Executing"),
            CommandExecuted = _ => events.Add("Executed"),
            CommandException = _ => events.Add("Exception"),
        };

        [Fact]
        public void PropertiesAndOperationsAreForwarded()
        {
            using var inner = new TestDataAdapter();
            using var adapter = new TracingDataAdapter(inner, new TracingContext(new TestTraceHandler()));

            adapter.ReturnProviderSpecificTypes = true;
            Assert.True(inner.ReturnProviderSpecificTypes);
            inner.ReturnProviderSpecificTypes = false;
            Assert.False(adapter.ReturnProviderSpecificTypes);
            adapter.UpdateBatchSize = 2;
            Assert.Equal(2, inner.UpdateBatchSize);
            inner.UpdateBatchSize = 3;
            Assert.Equal(3, adapter.UpdateBatchSize);
        }

        [Fact]
        public void DisposeTest()
        {
            var traceHandler = new TestTraceHandler();
#pragma warning disable CA2000
            var da = new TestDataAdapter();
#pragma warning restore CA2000
            var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler));
            Assert.False(da.IsDisposed);
            tracingDataAdapter.Dispose();
            Assert.True(da.IsDisposed);
        }

        [Fact]
        public void DisposeLeak()
        {
            int leakCount = 0;
            void Test()
            {
                Guid id = default;
                var traceHandler = new TestTraceHandler
                {
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.DataAdapter, info.Kind);
                        Assert.Equal(id, info.Id);
                        Assert.Equal(nameof(TracingDataAdapterTest), info.CreationMethod?.DeclaringType?.Name);
                        Assert.Equal(nameof(DisposeLeak), info.CreationMethod?.Name);
                        leakCount++;
                    },
                };
#pragma warning disable CA2000
                var da = new TestDataAdapter();
                var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler));
#pragma warning restore CA2000
                var info = tracingDataAdapter.GetPrivateFieldValue<DataAdapterInfo>("_info");
                id = info?.Id ?? default;
                Assert.Equal(0, leakCount);
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);
        }

        [Fact]
        public void Unused()
        {
            int unusedCount = 0;
            Guid id = default;
            var traceHandler = new TestTraceHandler
            {
                UnusedObjectDetected = (info) =>
                {
                    Assert.Equal(DbObjectKind.DataAdapter, info.Kind);
                    Assert.Equal(id, info.Id);
                    Assert.Equal(nameof(TracingDataAdapterTest), info.CreationMethod?.DeclaringType?.Name);
                    Assert.Equal(nameof(Unused), info.CreationMethod?.Name);
                    unusedCount++;
                },
            };
#pragma warning disable CA2000
            TracingDataAdapter CreateTracingDataAdapter() => new(new TestDataAdapter(), new TracingContext(traceHandler));
#pragma warning restore CA2000
            using (var tracingDataAdapter = CreateTracingDataAdapter())
            {
                var info = tracingDataAdapter.GetPrivateFieldValue<DataAdapterInfo>("_info");
                id = info?.Id ?? default;
                Assert.Equal(0, unusedCount);
            }
            Assert.Equal(1, unusedCount);
        }
    }
}
