using System.ComponentModel;
using System.Data.Common;
using System.Reflection;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    /// <summary>
    /// A provider factory that wraps another provider factory to add tracing functionality.
    /// </summary>
    public class TracingProviderFactory : DbProviderFactory
    {
        private readonly DbProviderFactory _innerFactory;

        internal DbProviderFactory InnerFactory => _innerFactory;

        internal TracingContextStore ContextStore { get; }

        /// <summary>
        /// Gets or sets a value indicating whether parameter validation is enabled.
        /// </summary>
        /// <remarks>
        /// The initial value is taken from the options, or from
        /// <see cref="DataAccessTrace.DefaultOptions"/> when no options are supplied.
        /// The value is captured when a connection, command, or batch is created.
        /// </remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public bool IsParameterValidationEnabled
        {
            get => ContextStore.IsParameterValidationEnabled;
            set => ContextStore.IsParameterValidationEnabled = value;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="TracingProviderFactory"/> class.
        /// </summary>
        /// <param name="innerFactory">The provider factory to wrap.</param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="innerFactory"/> is <see langword="null"/>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="innerFactory"/> is a <see cref="TracingProviderFactory"/> or, on .NET Framework,
        /// a <c>ConfiguredTracingProviderFactory</c>.
        /// </exception>
        public TracingProviderFactory(DbProviderFactory innerFactory) : this(innerFactory, DataAccessTrace.DefaultTraceHandler)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="TracingProviderFactory"/> class
        /// with the specified trace handler.
        /// </summary>
        /// <param name="innerFactory">The provider factory to wrap.</param>
        /// <param name="traceHandler">The trace handler to use for tracing.</param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="innerFactory"/> or <paramref name="traceHandler"/> is <see langword="null"/>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="innerFactory"/> is a <see cref="TracingProviderFactory"/> or, on .NET Framework,
        /// a <c>ConfiguredTracingProviderFactory</c>.
        /// </exception>
        public TracingProviderFactory(DbProviderFactory innerFactory, DataAccessTraceHandler traceHandler)
        {
            ArgumentNullException.ThrowIfNull(innerFactory);
            ArgumentNullException.ThrowIfNull(traceHandler);
            ThrowIfTracingFactory(innerFactory);
            _innerFactory = innerFactory;
            ContextStore = new TracingContextStore(traceHandler);
        }

        /// <summary>
        /// Initializes a new instance with tracing options.
        /// </summary>
        /// <param name="innerFactory">The provider factory to wrap.</param>
        /// <param name="options">The tracing settings to copy.</param>
        /// <exception cref="ArgumentNullException">The factory or options is null.</exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="innerFactory"/> is a <see cref="TracingProviderFactory"/> or, on .NET Framework,
        /// a <c>ConfiguredTracingProviderFactory</c>.
        /// </exception>
        public TracingProviderFactory(DbProviderFactory innerFactory, DataAccessTracingOptions options)
        {
            ArgumentNullException.ThrowIfNull(innerFactory);
            ArgumentNullException.ThrowIfNull(options);
            ThrowIfTracingFactory(innerFactory);
            _innerFactory = innerFactory;
            ContextStore = new TracingContextStore(options.TraceHandler, options);
        }

        // 二重にトレースされる組み合わせを拒否する。
        private static void ThrowIfTracingFactory(DbProviderFactory innerFactory)
        {
            if (innerFactory is TracingProviderFactory)
                throw new ArgumentException($"{nameof(innerFactory)} must not be {nameof(TracingProviderFactory)}.", nameof(innerFactory));
#if NETFRAMEWORK
            // 構成ファイルで置き換えを無効にした場合は二重にトレースされないが、構成ファイルの設定によって結果が変わらないよう、常に拒否する。
            if (innerFactory is ConfiguredTracingProviderFactory)
                throw new ArgumentException($"{nameof(innerFactory)} must not be {nameof(ConfiguredTracingProviderFactory)}. Specify the original provider factory instead.", nameof(innerFactory));
#endif
        }

        private protected TracingProviderFactory(Type innerFactoryType)
        {
            var fi = innerFactoryType.GetField("Instance", BindingFlags.Public | BindingFlags.Static)!;
            _innerFactory = (DbProviderFactory)fi.GetValue(null)!;
            ContextStore = new TracingContextStore(DataAccessTrace.DefaultTraceHandler);
        }

        internal TracingProviderFactory(DbProviderFactory innerFactory, TracingContext context)
        {
            _innerFactory = innerFactory;
            ContextStore = new TracingContextStore(context);
        }

        /// <inheritdoc />
        public override string ToString() => base.ToString() + ", InnerFactory: " + _innerFactory.ToString();

        //

        /// <inheritdoc />
        public override bool CanCreateDataSourceEnumerator => _innerFactory.CanCreateDataSourceEnumerator;

        /// <inheritdoc />
        public override DbCommand? CreateCommand()
        {
            var innerCommand = _innerFactory.CreateCommand();
            return innerCommand is null ? null : new TracingCommand(innerCommand, ContextStore.Current, null);
        }

        // TracingCommandBuilder を作成するデリゲート。DeriveParameters を提供する TracingCommandBuilder<T> を返せるかどうかを初回に判定して決める。
        // TracingCommandBuilder<T> の static キャッシュとは目的が異なり、作成したビルダーの型で判定できるため、ここで別に持つ。
        private Func<DbCommandBuilder, TracingContext, TracingCommandBuilder>? _commandBuilderFactory;

        /// <inheritdoc />
        public override DbCommandBuilder? CreateCommandBuilder()
        {
            var innerBuilder = _innerFactory.CreateCommandBuilder();
            if (innerBuilder is null)
                return null;

            _commandBuilderFactory ??= CreateCommandBuilderFactory(innerBuilder.GetType());
            return _commandBuilderFactory(innerBuilder, ContextStore.Current);

            Func<DbCommandBuilder, TracingContext, TracingCommandBuilder> CreateCommandBuilderFactory(Type innerBuilderType)
            {
                var canDeriveParameters = innerBuilderType.GetMethod("DeriveParameters", BindingFlags.Public | BindingFlags.Static) is not null
                    // TracingCommandBuilder<T> の static な DeriveParameters は、ビルダーの型を調べるために TracingProviderFactory<T> 経由で T.Instance を参照する。
                    // Instance フィールドのないファクトリー (RegisterFactory でインスタンスを登録したものなど) では使えないため、ジェネリック版を作らない。
                    && _innerFactory.GetType().GetField("Instance", BindingFlags.Public | BindingFlags.Static) is { } fi
                    && typeof(DbProviderFactory).IsAssignableFrom(fi.FieldType);

                if (!canDeriveParameters)
                    return static (builder, context) => new TracingCommandBuilder(builder, context);

                var mi = typeof(TracingProviderFactory).GetMethod(nameof(CreateGenericCommandBuilder), BindingFlags.NonPublic | BindingFlags.Static)!
                    .MakeGenericMethod(_innerFactory.GetType());
                return (Func<DbCommandBuilder, TracingContext, TracingCommandBuilder>)Delegate.CreateDelegate(typeof(Func<DbCommandBuilder, TracingContext, TracingCommandBuilder>), mi);
            }
        }

        // リフレクションで MakeGenericMethod するため、ローカル関数ではなくメソッドにしている。
        private static TracingCommandBuilder<TDbProviderFactory> CreateGenericCommandBuilder<TDbProviderFactory>(DbCommandBuilder innerBuilder, TracingContext context)
            where TDbProviderFactory : DbProviderFactory
            => new(innerBuilder, context);

        /// <inheritdoc />
        public override DbConnection? CreateConnection()
        {
            var innerConnection = _innerFactory.CreateConnection();
            return innerConnection is null ? null : new TracingConnection(innerConnection, ContextStore.Current, this);
        }

        /// <inheritdoc />
        public override DbConnectionStringBuilder? CreateConnectionStringBuilder() => _innerFactory.CreateConnectionStringBuilder();

        /// <inheritdoc />
        public override DbDataAdapter? CreateDataAdapter()
        {
            var innerAdapter = _innerFactory.CreateDataAdapter();
            return innerAdapter is null ? null : new TracingDataAdapter(innerAdapter, ContextStore.Current);
        }

        /// <inheritdoc />
        public override DbDataSourceEnumerator? CreateDataSourceEnumerator() => _innerFactory.CreateDataSourceEnumerator();

        /// <inheritdoc />
        public override DbParameter? CreateParameter() => _innerFactory.CreateParameter();

#if !NETFRAMEWORK
        /// <inheritdoc />
        public override bool CanCreateCommandBuilder => _innerFactory.CanCreateCommandBuilder;
        /// <inheritdoc />
        public override bool CanCreateDataAdapter => _innerFactory.CanCreateDataAdapter;
#endif

#if NET
        /// <inheritdoc />
        public override bool CanCreateBatch => _innerFactory.CanCreateBatch;

        /// <inheritdoc />
        public override DbBatch CreateBatch()
        {
            var innerBatch = _innerFactory.CreateBatch();
            return new TracingBatch(innerBatch, ContextStore.Current, null);
        }

        /// <inheritdoc />
        public override DbBatchCommand CreateBatchCommand() => _innerFactory.CreateBatchCommand();

        private bool? _customDataSource;

        /// <inheritdoc />
        public override DbDataSource CreateDataSource(string connectionString)
        {
            if (_customDataSource != false)
            {
                var innerDataSource = _innerFactory.CreateDataSource(connectionString);
                // 初回のみ型で判定し、以降は判定結果に従う。
                if (_customDataSource == true || innerDataSource.GetType().FullName != "System.Data.Common.DefaultDataSource")
                {
                    _customDataSource = true;
                    return new TracingDataSource(innerDataSource, this);
                }
                _customDataSource = false;
                innerDataSource.Dispose();
            }
            // DefaultDataSource は CreateDataSource を呼び出されたインスタンスの DbProviderFactory を使って動作する。
            // _innerFactory.CreateDataSource だと _innerFactory を使用した DefaultDataSource が作成されるため、
            // base を呼び出すことで TracingProviderFactory を使用した DefaultDataSource を作成することができる。
            return base.CreateDataSource(connectionString);
        }
#endif
    }

    internal sealed class TracingProviderFactory<TDbProviderFactory>() : TracingProviderFactory(typeof(TDbProviderFactory))
        where TDbProviderFactory : DbProviderFactory
    {
        public static readonly TracingProviderFactory<TDbProviderFactory> Instance = new();

        public override DbCommandBuilder? CreateCommandBuilder()
        {
            var innerBuilder = InnerFactory.CreateCommandBuilder();
            return innerBuilder is null ? null : new TracingCommandBuilder<TDbProviderFactory>(innerBuilder, ContextStore.Current);
        }
    }
}
