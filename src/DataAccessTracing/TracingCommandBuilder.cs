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
        private readonly TracingContext _context;
        private readonly CommandBuilderInfo _info;

        internal TracingCommandBuilder(DbCommandBuilder innerBuilder, TracingContext context)
        {
            _innerBuilder = innerBuilder;
            _traceHandler = context.TraceHandler;
            _context = context;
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

        protected override void SetRowUpdatingHandler(DbDataAdapter adapter)
        {
            var tracingDataAdapter = adapter as TracingDataAdapter;

            // SetRowUpdatingHandler は base.DataAdapter が変更されたときに呼ばれる。
            if (adapter == base.DataAdapter)
            {
                // Old Adapter
                tracingDataAdapter?.RowUpdating -= TracingDataAdapter_RowUpdating;
                _innerBuilder.DataAdapter = null;
            }
            else
            {
                // New Adapter
                tracingDataAdapter?.RowUpdating += TracingDataAdapter_RowUpdating;
                _innerBuilder.DataAdapter = tracingDataAdapter?.GetInnerDataAdapter() ?? adapter;
            }
        }

        void TracingDataAdapter_RowUpdating(object? sender, RowUpdatingEventArgs e)
        {
            // TracingDataAdapter での実行
            if (e is TracingRowUpdatingEventArgs)
                RowUpdatingHandler(e);
            // InnerDataAdapter での実行
            else
                _innerBuilder.SetAllValues = SetAllValues;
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
            TracingCommand? tracingCommand = command as TracingCommand;
            DbCommand? oldInnerCommand = null;
            TracingConnection? tracingConnection = null;
            TracingTransaction? tracingTransaction = null;
            if (tracingCommand is not null)
            {
                command = oldInnerCommand = tracingCommand.GetInnerCommand();
                tracingConnection = tracingCommand.Connection as TracingConnection;
                tracingTransaction = tracingCommand.Transaction as TracingTransaction;
            }
            _initializeCommand ??= CreateInnerBuilderMethodDelegate<Func<DbCommand?, DbCommand>>();
            command = _initializeCommand(command);
            if (command is not TracingCommand)
            {
                if (command == oldInnerCommand)
                {
                    command = tracingCommand!;
                }
                else
                {
                    var connection = command.Connection;
                    if (tracingConnection is not null && tracingConnection.InnerConnection == connection)
                        connection = tracingConnection;
                    var trans = command.Transaction;
                    if (tracingTransaction is not null && tracingTransaction.InnerTransaction == trans)
                        trans = tracingTransaction;
#pragma warning disable CA2000
                    command = new TracingCommand(command, _context, null) { Connection = connection, Transaction = trans };
#pragma warning restore CA2000
                }
            }
            return command;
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

        public override void RefreshSchema()
        {
            base.RefreshSchema();
            _innerBuilder.RefreshSchema();
        }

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
            static DbCommand? GetInnerCommand(DbCommand? command)
                => (command as TracingCommand)?.GetInnerCommand() ?? command;

            if (DataAdapter is TracingDataAdapter tracingDataAdapter)
            {
                var innerDataAdapter = tracingDataAdapter.GetInnerDataAdapter();
                innerDataAdapter.SelectCommand = GetInnerCommand(tracingDataAdapter.SelectCommand);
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
