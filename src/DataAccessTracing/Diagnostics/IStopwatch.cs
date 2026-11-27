namespace DataAccessTracing.Diagnostics
{
    internal interface IStopwatch
    {
        TimeSpan Elapsed { get; }
        void Start();
        void Stop();
        void Reset();
    }
}
