using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Tests.Mocks
{
    internal sealed class TestStopwatch : IStopwatch
    {
        private bool _isRunning;

        public TimeSpan Elapsed { get; private set; }

        public void Start() => _isRunning = true;

        public void Stop() => _isRunning = false;

        public void Reset()
        {
            _isRunning = false;
            Elapsed = TimeSpan.Zero;
        }

        public void Advance(TimeSpan duration)
        {
            if (duration < TimeSpan.Zero)
                throw new ArgumentOutOfRangeException(nameof(duration));

            if (_isRunning)
                Elapsed += duration;
        }
    }
}
