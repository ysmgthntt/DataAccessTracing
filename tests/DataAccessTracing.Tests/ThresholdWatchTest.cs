using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class ThresholdWatchTest
    {
        [Fact]
        public void TimerElapsedBeforeStartReturnsIsDisposedAndNotifiesOnce()
        {
            // しきい値が短いと、 Start がタイマーを受け取る前に発生することがある。その場合も通知は 1 回だけで、タイマーは Start で破棄される。
            var scheduler = new TestTimerScheduler { FiresOnSchedule = true };
            var info = new DataReaderInfo(null, Guid.NewGuid(), null, SystemStopwatch.Factory());
            var notified = new List<DataReaderInfo>();

            var watch = ThresholdWatch<DataReaderInfo>.Start(new TestTraceHandler(), info, (_, i) => notified.Add(i), TimeSpan.FromMilliseconds(1), scheduler);

            Assert.Same(info, Assert.Single(notified));
            var timer = Assert.Single(scheduler.Timers);
            Assert.True(timer.IsDisposed);

            // 停止済みのため、その後の停止や発生では何もしない。
            watch.Stop();
            timer.Fire();
            Assert.Single(notified);
        }
    }
}
