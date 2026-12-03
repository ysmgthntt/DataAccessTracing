using System.Data;

namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides information about a database command parameter.
    /// </summary>
    public sealed class ParameterInfo
    {
        /// <summary>
        /// Gets the name of the parameter.
        /// </summary>
        public string ParameterName { get; }

        /// <summary>
        /// Gets the value of the parameter.
        /// </summary>
        public object? Value { get; }

        /// <summary>
        /// Gets the database type of the parameter.
        /// </summary>
        public DbType DbType { get; }

        /// <summary>
        /// Gets the direction of the parameter.
        /// </summary>
        public ParameterDirection Direction { get; }

        /// <summary>
        /// Gets whether <see cref="Value"/> has been replaced with a masked value.
        /// </summary>
        /// <remarks>
        /// This is <see langword="true"/> when the parameter name matches a sensitive keyword
        /// and <see cref="DataAccessTracingOptions.IsParameterInfoValueMaskingEnabled"/> is enabled.
        /// </remarks>
        public bool IsValueMasked { get; }

        internal ParameterInfo(string parameterName, object? value, DbType dbType, ParameterDirection direction, bool isValueMasked = false)
        {
            ParameterName = parameterName;
            Value = value;
            DbType = dbType;
            Direction = direction;
            IsValueMasked = isValueMasked;
        }
    }
}
