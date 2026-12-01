using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    internal class TracingCommandBuilder : DbCommandBuilder
    {
        private readonly DbCommandBuilder _innerBuilder;
        private readonly DataAccessTraceHandler _traceHandler;
        private readonly CommandBuilderInfo _info;

        internal TracingCommandBuilder(DbCommandBuilder innerBuilder, TracingContext context)
        {
            _innerBuilder = innerBuilder;
            _traceHandler = context.TraceHandler;
            _info = new(context);
        }

        // for Test
        internal TracingCommandBuilder(DbCommandBuilder innerBuilder, DataAccessTraceHandler traceHandler)
            : this(innerBuilder, new TracingContext(traceHandler, false))
        { }

        private Action<DbParameter, DataRow, StatementType, bool>? _applyParameterInfo;

        protected override void ApplyParameterInfo(DbParameter parameter, DataRow row, StatementType statementType, bool whereClause)
        {
            SetDataAdapter();
            _applyParameterInfo ??= CreateInnerBuilderMethodDelegate<Action<DbParameter, DataRow, StatementType, bool>>();
            _applyParameterInfo(parameter, row, statementType, whereClause);
        }

        private Func<int, string>? _getParameterNameByOrdinal;

        protected override string GetParameterName(int parameterOrdinal)
        {
            SetDataAdapter();
            _getParameterNameByOrdinal ??= CreateInnerBuilderMethodDelegate<Func<int, string>>([typeof(int)]);
            return _getParameterNameByOrdinal(parameterOrdinal);
        }

        private Func<string, string>? _getParameterNameByName;

        protected override string GetParameterName(string parameterName)
        {
            SetDataAdapter();
            _getParameterNameByName ??= CreateInnerBuilderMethodDelegate<Func<string, string>>([typeof(string)]);
            return _getParameterNameByName(parameterName);
        }

        private Func<int, string>? _getParameterPlaceholder;

        protected override string GetParameterPlaceholder(int parameterOrdinal)
        {
            SetDataAdapter();
            _getParameterPlaceholder ??= CreateInnerBuilderMethodDelegate<Func<int, string>>();
            return _getParameterPlaceholder(parameterOrdinal);
        }

        private Action<DbDataAdapter>? _setRowUpdatingHandler;

        protected override void SetRowUpdatingHandler(DbDataAdapter adapter)
        {
            SetDataAdapter();
            if (adapter is TracingDataAdapter tracingDataAdapter)
                adapter = tracingDataAdapter.GetInnerDataAdapter();
            _setRowUpdatingHandler ??= CreateInnerBuilderMethodDelegate<Action<DbDataAdapter>>();
            _setRowUpdatingHandler(adapter);
        }

        //

        public override CatalogLocation CatalogLocation
        {
            get => _innerBuilder.CatalogLocation;
            set => _innerBuilder.CatalogLocation = value;
        }

#if NET
        [AllowNull]
#endif
        public override string CatalogSeparator
        {
            get => _innerBuilder.CatalogSeparator;
            set => _innerBuilder.CatalogSeparator = value;
        }

        public override ConflictOption ConflictOption
        {
            get => _innerBuilder.ConflictOption;
            set => _innerBuilder.ConflictOption = value;
        }

        private Func<DbCommand, DataTable>? _getSchemaTable;

        protected override DataTable GetSchemaTable(DbCommand sourceCommand)
        {
            SetDataAdapter();
            if (sourceCommand is TracingCommand tracingCommand)
                sourceCommand = tracingCommand.GetInnerCommand();
            _getSchemaTable ??= CreateInnerBuilderMethodDelegate<Func<DbCommand, DataTable>>();
            return _getSchemaTable(sourceCommand);
        }

        private Func<DbCommand?, DbCommand>? _initializeCommand;

        protected override DbCommand InitializeCommand(DbCommand? command)
        {
            SetDataAdapter();
            if (command is TracingCommand tracingCommand)
                command = tracingCommand.GetInnerCommand();
            _initializeCommand ??= CreateInnerBuilderMethodDelegate<Func<DbCommand?, DbCommand>>();
            return _initializeCommand(command);
        }

        public override string QuoteIdentifier(string unquotedIdentifier) => _innerBuilder.QuoteIdentifier(unquotedIdentifier);

#if NET
        [AllowNull]
#endif
        public override string QuotePrefix
        {
            get => _innerBuilder.QuotePrefix;
            set => _innerBuilder.QuotePrefix = value;
        }

#if NET
        [AllowNull]
#endif
        public override string QuoteSuffix
        {
            get => _innerBuilder.QuoteSuffix;
            set => _innerBuilder.QuoteSuffix = value;
        }

        public override void RefreshSchema() => _innerBuilder.RefreshSchema();

#if NET
        [AllowNull]
#endif
        public override string SchemaSeparator
        {
            get => _innerBuilder.SchemaSeparator;
            set => _innerBuilder.SchemaSeparator = value;
        }

        public override string UnquoteIdentifier(string quotedIdentifier) => _innerBuilder.UnquoteIdentifier(quotedIdentifier);

        //

        private TDelegate CreateInnerBuilderMethodDelegate<TDelegate>([CallerMemberName] string methodName = "")
            where TDelegate : Delegate
            => CreateInnerBuilderMethodDelegate<TDelegate>(null, methodName);

        private TDelegate CreateInnerBuilderMethodDelegate<TDelegate>(Type[]? types, [CallerMemberName] string methodName = "")
            where TDelegate : Delegate
        {
            MethodInfo mi = types is null
                ? _innerBuilder.GetType().GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance)!
                : _innerBuilder.GetType().GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance, null, types, null)!;
            var d = (TDelegate)Delegate.CreateDelegate(typeof(TDelegate), _innerBuilder, mi);
            return d;
        }

        private void SetDataAdapter()
        {
            var da = DataAdapter;
            if (da is TracingDataAdapter tracingDataAdapter)
            {
                var innerDataAdapter = tracingDataAdapter.GetInnerDataAdapter();
                var innerCommand = (tracingDataAdapter.SelectCommand as TracingCommand)?.GetInnerCommand();
                innerDataAdapter.SelectCommand = innerCommand;
                _innerBuilder.DataAdapter = innerDataAdapter;
            }
            else
            {
                _innerBuilder.DataAdapter = da;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _innerBuilder.Dispose();

            base.Dispose(disposing);

            // dispose check
            if (disposing)
                GC.SuppressFinalize(this);
        }

        // dispose check
        ~TracingCommandBuilder()
        {
            try
            {
                _traceHandler.OnDisposeLeakDetected(_info);
            }
            catch { }
        }
    }

    internal sealed class TracingCommandBuilder<TDbProviderFactory> : TracingCommandBuilder
        where TDbProviderFactory : DbProviderFactory
    {
        // public for Activator
#pragma warning disable IDE0290
        public TracingCommandBuilder(DbCommandBuilder innerBuilder, TracingContext context) : base(innerBuilder, context)
        {
        }
#pragma warning restore IDE0290

        private static bool s_noDeriveParametersMethod;
        private static Action<DbCommand>? s_deriveParametersMethodProxy;

        private static Action<DbCommand>? CreateDeriveParametersMethodProxy()
        {
            var innerFactory = TracingProviderFactory<TDbProviderFactory>.Instance.InnerFactory;
            using var cb = innerFactory.CreateCommandBuilder();
            if (cb is null)
            {
                s_noDeriveParametersMethod = true;
                return null;
            }
            var mi = cb.GetType().GetMethod(nameof(DeriveParameters), BindingFlags.Public | BindingFlags.Static);
            if (mi is null)
            {
                s_noDeriveParametersMethod = true;
                return null;
            }

            var parameters = mi.GetParameters();
            if (parameters.Length != 1)
            {
                s_noDeriveParametersMethod = true;
                return null;
            }

            // void CallDeriveParameters(DbCommand command) => XxxCommandBuilder.DeriveParameters((XxxCommand)command);
            var inputParam = Expression.Parameter(typeof(DbCommand), "command");
            var targetParamType = parameters[0].ParameterType;
            var castParam = Expression.Convert(inputParam, targetParamType);
            var body = Expression.Call(mi, castParam);
            var lambda = Expression.Lambda<Action<DbCommand>>(body, inputParam);
            var method = lambda.Compile();
            return method;
        }

        public static void DeriveParameters(TracingCommand command)
        {
            ArgumentNullException.ThrowIfNull(command);

            var innerCommand = command.GetInnerCommand();

            if (s_deriveParametersMethodProxy is null)
            {
                if (s_noDeriveParametersMethod || (s_deriveParametersMethodProxy = CreateDeriveParametersMethodProxy()) is null)
                    throw new NotSupportedException($"{typeof(TDbProviderFactory).Name} does not support parameter discovery.");
            }

            s_deriveParametersMethodProxy(innerCommand);
        }
    }
}
