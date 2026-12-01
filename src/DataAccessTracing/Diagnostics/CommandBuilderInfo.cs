namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides information about a database command builder.
    /// </summary>
    public sealed class CommandBuilderInfo : DbObjectInfo
    {
        internal CommandBuilderInfo(TracingContext context) : base(DbObjectKind.CommandBuilder, context) { }
    }
}
