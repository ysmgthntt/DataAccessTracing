using System.Reflection;

namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides information about a database command or batch.
    /// </summary>
    public sealed class CommandInfo : DbObjectInfo
    {
        /// <summary>
        /// Gets the command text.
        /// </summary>
        /// <remarks>
        /// This property is populated only when
        /// <see cref="DataAccessTraceHandler.OnUnusedObjectDetected"/> is invoked.
        /// The value represents the command text at the time the command was detected as unused.
        /// </remarks>
        public string? CommandText { get; internal set; }

        internal CommandInfo(TracingContext context, bool isBatch = false) : base(isBatch ? DbObjectKind.Batch : DbObjectKind.Command, context) { }

        // ラッパーのないコマンドを DataAdapter の Update で実行する場合は、作成したメソッドが分からないため、 Update の呼び出し元を渡す。
        internal CommandInfo(MethodBase? creationMethod) : base(DbObjectKind.Command, creationMethod) { }
    }
}
