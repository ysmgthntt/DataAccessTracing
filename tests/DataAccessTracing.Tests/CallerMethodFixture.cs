namespace DataAccessTracing.Tests
{
    public class CallerMethodFixture : IDisposable
    {
        public static readonly ManualResetEvent Finished = new(true);

        private static int s_count;

        public CallerMethodFixture()
        {
            if (Interlocked.Increment(ref s_count) == 1)
                Finished.Reset();
        }

        public void Dispose()
        {
            if (Interlocked.Decrement(ref s_count) == 0)
                Finished.Set();
        }
    }
}
