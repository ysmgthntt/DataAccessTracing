namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Serves as the base class for exceptions specific to DataAccessTracing.
    /// </summary>
    public abstract class DataAccessTracingException : Exception
    {
        internal DataAccessTracingException() { }

        internal DataAccessTracingException(string message) : base(message) { }
    }
}
