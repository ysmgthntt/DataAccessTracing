using System.Reflection;
using DataAccessTracing.Internal;

namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides base information about a database object.
    /// </summary>
    public abstract class DbObjectInfo
    {
        /// <summary>
        /// Gets the unique identifier of the object, assigned when the object is created.
        /// </summary>
        public Guid Id { get; }

        /// <summary>
        /// Gets the kind of database object.
        /// </summary>
        public DbObjectKind Kind { get; }

        /// <summary>
        /// Gets the method that created this object.
        /// </summary>
        /// <remarks>
        /// This property may return <see langword="null" /> if the calling method
        /// cannot be determined, including when called from an asynchronous method,
        /// or if <see cref="DataAccessTracingOptions.IsCallerMethodCaptureEnabled"/> is <see langword="false"/>.
        /// </remarks>
        public MethodBase? CreationMethod { get; }

        internal DbObjectInfo(DbObjectKind kind, TracingContext context)
            : this(kind, CallerMethodResolver.GetCallerMethod(2 /* 5 */, context))
        {
        }

        // 非同期メソッドの await の後に作成する場合は、作成時点のスタックに呼び出し元のフレームがないため、await の前に取得した値を渡す。
        internal DbObjectInfo(DbObjectKind kind, MethodBase? creationMethod)
        {
            Id = Guid.NewGuid();
            Kind = kind;
            CreationMethod = creationMethod;
        }

        private bool _used;
        internal bool IsUsed => _used;
        internal void Used() => _used = true;
    }
}
