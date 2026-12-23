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

        protected override void ApplyParameterInfo(DbParameter parameter, DataRow row, StatementType statementType, bool whereClause)
        {
            SetDataAdapter();
            ApplyInnerParameterInfo(_innerBuilder, parameter, row, statementType, whereClause);
        }

        protected override string GetParameterName(int parameterOrdinal)
        {
            SetDataAdapter();
            return GetInnerParameterName(_innerBuilder, parameterOrdinal);
        }

        protected override string GetParameterName(string parameterName)
        {
            SetDataAdapter();
            return GetInnerParameterName(_innerBuilder, parameterName);
        }

        protected override string GetParameterPlaceholder(int parameterOrdinal)
        {
            SetDataAdapter();
            return GetInnerParameterPlaceholder(_innerBuilder, parameterOrdinal);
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

        private void TracingDataAdapter_RowUpdating(object? sender, RowUpdatingEventArgs e)
        {
            // どちらのアダプターで実行しているかは、イベント引数の型で判定する。 UpdateBatchSize は Update の途中で変更できるため、判定に使わない。

            // TracingDataAdapter での実行 (内部のアダプターにイベントがない場合)。コマンドはこのビルダーが作る。
            if (e is TracingRowUpdatingEventArgs)
                RowUpdatingHandler(e);
            // InnerDataAdapter での実行。コマンドは内部のビルダーが作る。
            // SetAllValues は virtual ではなく、設定時に転送できないため、コマンドを作る前に合わせる。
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

        protected override DataTable GetSchemaTable(DbCommand sourceCommand)
        {
            SetDataAdapter();
            if (sourceCommand is TracingCommand tracingCommand)
                sourceCommand = tracingCommand.GetInnerCommand();
            return GetInnerSchemaTable(_innerBuilder, sourceCommand);
        }

        protected override DbCommand InitializeCommand(DbCommand? command)
        {
            SetDataAdapter();
            TracingCommand? tracingCommand = command as TracingCommand;
            DbCommand? oldInnerCommand = null;
            if (tracingCommand is not null)
                command = oldInnerCommand = tracingCommand.GetInnerCommand();
            // command が null の場合、内部のビルダーは SelectCommand の接続とトランザクションでコマンドを新しく作る。
            // そのため SelectCommand のラッパーと対応付け、 TracingConnection.Wrap で別のラッパーが作られないようにする。
            var sourceCommand = tracingCommand ?? (DataAdapter?.SelectCommand as TracingCommand);
            var tracingConnection = sourceCommand?.Connection as TracingConnection;
            var tracingTransaction = sourceCommand?.Transaction as TracingTransaction;
            command = InitializeInnerCommand(_innerBuilder, command);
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

        // 内部のビルダーの protected メソッドを呼ぶ手段。直接は呼べない。
        // 基底クラスのメソッドとして取得しても、仮想呼び出しのためプロバイダーの override が実行される。
#if NET
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(ApplyParameterInfo))]
        private static extern void ApplyInnerParameterInfo(DbCommandBuilder builder, DbParameter parameter, DataRow row, StatementType statementType, bool whereClause);

        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(GetParameterName))]
        private static extern string GetInnerParameterName(DbCommandBuilder builder, int parameterOrdinal);

        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(GetParameterName))]
        private static extern string GetInnerParameterName(DbCommandBuilder builder, string parameterName);

        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(GetParameterPlaceholder))]
        private static extern string GetInnerParameterPlaceholder(DbCommandBuilder builder, int parameterOrdinal);

        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(GetSchemaTable))]
        private static extern DataTable GetInnerSchemaTable(DbCommandBuilder builder, DbCommand sourceCommand);

        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(InitializeCommand))]
        private static extern DbCommand InitializeInnerCommand(DbCommandBuilder builder, DbCommand? command);
#else
        private delegate void ApplyParameterInfoDelegate(DbCommandBuilder builder, DbParameter parameter, DataRow row, StatementType statementType, bool whereClause);

        private static ApplyParameterInfoDelegate? s_applyParameterInfo;
        private static Func<DbCommandBuilder, int, string>? s_getParameterNameByOrdinal;
        private static Func<DbCommandBuilder, string, string>? s_getParameterNameByName;
        private static Func<DbCommandBuilder, int, string>? s_getParameterPlaceholder;
        private static Func<DbCommandBuilder, DbCommand, DataTable>? s_getSchemaTable;
        private static Func<DbCommandBuilder, DbCommand?, DbCommand>? s_initializeCommand;

        private static void ApplyInnerParameterInfo(DbCommandBuilder builder, DbParameter parameter, DataRow row, StatementType statementType, bool whereClause)
            => (s_applyParameterInfo ??= CreateOpenDelegate<ApplyParameterInfoDelegate>(nameof(ApplyParameterInfo)))(builder, parameter, row, statementType, whereClause);

        private static string GetInnerParameterName(DbCommandBuilder builder, int parameterOrdinal)
            => (s_getParameterNameByOrdinal ??= CreateOpenDelegate<Func<DbCommandBuilder, int, string>>(nameof(GetParameterName), [typeof(int)]))(builder, parameterOrdinal);

        private static string GetInnerParameterName(DbCommandBuilder builder, string parameterName)
            => (s_getParameterNameByName ??= CreateOpenDelegate<Func<DbCommandBuilder, string, string>>(nameof(GetParameterName), [typeof(string)]))(builder, parameterName);

        private static string GetInnerParameterPlaceholder(DbCommandBuilder builder, int parameterOrdinal)
            => (s_getParameterPlaceholder ??= CreateOpenDelegate<Func<DbCommandBuilder, int, string>>(nameof(GetParameterPlaceholder)))(builder, parameterOrdinal);

        private static DataTable GetInnerSchemaTable(DbCommandBuilder builder, DbCommand sourceCommand)
            => (s_getSchemaTable ??= CreateOpenDelegate<Func<DbCommandBuilder, DbCommand, DataTable>>(nameof(GetSchemaTable)))(builder, sourceCommand);

        private static DbCommand InitializeInnerCommand(DbCommandBuilder builder, DbCommand? command)
            => (s_initializeCommand ??= CreateOpenDelegate<Func<DbCommandBuilder, DbCommand?, DbCommand>>(nameof(InitializeCommand)))(builder, command);

        private static TDelegate CreateOpenDelegate<TDelegate>(string methodName, Type[]? types = null)
            where TDelegate : Delegate
        {
            MethodInfo mi = types is null
                ? typeof(DbCommandBuilder).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance)!
                : typeof(DbCommandBuilder).GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance, null, types, null)!;
            return (TDelegate)Delegate.CreateDelegate(typeof(TDelegate), mi);
        }
#endif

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
        ~TracingCommandBuilder() => DataAccessTraceHandler.NotifyDisposeLeak(_traceHandler, _info);
    }

    internal sealed class TracingCommandBuilder<TDbProviderFactory>(DbCommandBuilder innerBuilder, TracingContext context) : TracingCommandBuilder(innerBuilder, context)
        where TDbProviderFactory : DbProviderFactory
    {
        // null は未初期化、Value が null はプロバイダーがパラメーター探索に対応していないことを表す。
        // volatile により初期化済みの StrongBox として公開されるため、複数スレッドから呼ばれても判定は一致する（生成が重複するだけ）。
        private static volatile StrongBox<Action<DbCommand>?>? s_deriveParametersMethod;

        private static Action<DbCommand>? GetDeriveParametersMethod()
            => (s_deriveParametersMethod ??= new(CreateDeriveParametersMethod())).Value;

        private static Action<DbCommand>? CreateDeriveParametersMethod()
        {
            // DeriveParameters は static で、ビルダーのインスタンスを作成せずに呼ばれることもあるため、
            // 内部のビルダーの型を知るために一時的にビルダーを作成する。
            var innerFactory = TracingProviderFactory<TDbProviderFactory>.Instance.InnerFactory;
            using var cb = innerFactory.CreateCommandBuilder();
            if (cb is null)
                return null;

            var mi = cb.GetType().GetMethod(nameof(DeriveParameters), BindingFlags.Public | BindingFlags.Static);
            if (mi is null)
                return null;

            var parameters = mi.GetParameters();
            if (parameters.Length != 1)
                return null;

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

            var deriveParameters = GetDeriveParametersMethod()
                ?? throw new NotSupportedException($"{typeof(TDbProviderFactory).Name} does not support parameter discovery.");
            deriveParameters(innerCommand);
        }
    }
}
