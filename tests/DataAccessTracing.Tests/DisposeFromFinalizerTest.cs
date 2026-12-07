using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

// Dispose(false) を直接呼び出して確認するため、 using での Dispose はしない。
#pragma warning disable CA2000

namespace DataAccessTracing.Tests
{
    // Component 派生のオブジェクトは、ファイナライザーから Dispose(false) が呼ばれる。
    // その場合は Dispose リークとして通知済みのため、未使用の通知はしないことを確認する。
    public class DisposeFromFinalizerTest
    {
        private static void InvokeDispose(object target, bool disposing)
        {
            var method = target.GetType().GetMethod("Dispose", BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(bool)], null)!;
            method.Invoke(target, [disposing]);
        }

        private static TestTraceHandler CreateHandler(List<DbObjectInfo> unusedObjects)
            => new()
            {
                UnusedObjectDetected = info =>
                {
                    unusedObjects.Add(info);
                    throw new InvalidOperationException("Unused object detected.");
                },
                DisposeLeakDetected = _ => { },
            };

        private static void AssertNotNotifiedWhenNotDisposing(object target, List<DbObjectInfo> unusedObjects)
        {
            // ハンドラーが例外を投げても、 Dispose(false) からは呼ばれないため例外にならない。
            InvokeDispose(target, false);
            GC.SuppressFinalize(target);
            Assert.Empty(unusedObjects);
        }

        [Fact]
        public void Connection()
        {
            var unusedObjects = new List<DbObjectInfo>();
            var handler = CreateHandler(unusedObjects);
            using var inner = new TestConnection();
            AssertNotNotifiedWhenNotDisposing(new TracingConnection(inner, handler), unusedObjects);

            using var inner2 = new TestConnection();
            var connection = new TracingConnection(inner2, handler);
            Assert.Throws<InvalidOperationException>(() => connection.Dispose());
            Assert.Single(unusedObjects);
        }

        [Fact]
        public void Command()
        {
            var unusedObjects = new List<DbObjectInfo>();
            var handler = CreateHandler(unusedObjects);
            using var inner = new TestCommand();
            AssertNotNotifiedWhenNotDisposing(new TracingCommand(inner, handler), unusedObjects);

            using var inner2 = new TestCommand();
            var command = new TracingCommand(inner2, handler);
            Assert.Throws<InvalidOperationException>(() => command.Dispose());
            Assert.Single(unusedObjects);
        }

        [Fact]
        public void DataAdapter()
        {
            var unusedObjects = new List<DbObjectInfo>();
            var handler = CreateHandler(unusedObjects);
            using var inner = new TestDataAdapter();
            AssertNotNotifiedWhenNotDisposing(new TracingDataAdapter(inner, new TracingContext(handler, false)), unusedObjects);

            using var inner2 = new TestDataAdapter();
            var adapter = new TracingDataAdapter(inner2, new TracingContext(handler, false));
            Assert.Throws<InvalidOperationException>(() => adapter.Dispose());
            Assert.Single(unusedObjects);
        }
    }
}
