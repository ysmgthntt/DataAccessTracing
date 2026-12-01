namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides information about a database data source.
    /// </summary>
    public sealed class DataSourceInfo : DbObjectInfo
    {
        internal DataSourceInfo(TracingContext context) : base(DbObjectKind.DataSource, context) { }
    }
}
