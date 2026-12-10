using System.ComponentModel;
using System.Reflection;
using DataAccessTracing.Monitoring;

namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides information about a database data reader.
    /// </summary>
    public sealed class DataReaderInfo : DbObjectInfo
    {
        /// <summary>
        /// Gets the identifier of the command execution associated with the data reader.
        /// </summary>
        /// <remarks>
        /// For a batch, this is the first command execution's identifier, or a new identifier
        /// if the batch contains no commands.
        /// </remarks>
        public Guid ExecutionId { get; }

        /// <summary>
        /// Gets the identifier of the batch execution associated with the data reader.
        /// </summary>
        /// <remarks>
        /// This is <see langword="null" /> when the reader was not created by a batch execution.
        /// </remarks>
#if !NET
        [EditorBrowsable(EditorBrowsableState.Never)]
#endif
        public Guid? BatchExecutionId { get; }

        /// <summary>
        /// Gets the number of rows read by the data reader.
        /// </summary>
        public int RowCount { get; private set; }

        /// <summary>
        /// Gets the duration for which the data reader was open.
        /// </summary>
        public TimeSpan Duration => _sw.Elapsed;

        private readonly IStopwatch _sw;

        internal DataReaderInfo(MethodBase? creationMethod, Guid executionId, Guid? batchExecutionId, IStopwatch stopwatch) : base(DbObjectKind.DataReader, creationMethod)
        {
            ExecutionId = executionId;
            BatchExecutionId = batchExecutionId;
            _sw = stopwatch;
            _sw.Start();
        }

        internal void Close(int rowCount)
        {
            _sw.Stop();
            RowCount = rowCount;
        }
    }
}
