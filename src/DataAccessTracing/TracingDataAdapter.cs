using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    internal sealed class TracingDataAdapter : DbDataAdapter
    {
        private readonly DbDataAdapter _innerAdapter;
        private readonly DataAccessTraceHandler _traceHandler;
        private readonly TracingContext _context;
        private readonly DataAdapterInfo _info;

        internal TracingDataAdapter(DbDataAdapter innerAdapter, TracingContext context)
        {
            _innerAdapter = innerAdapter;
            _traceHandler = context.TraceHandler;
            _context = context;
            _info = new(context);

            _innerAdapter.FillError += InnerAdapter_FillError;

            // ????
            // https://github.com/dotnet/runtime/blob/main/src/libraries/System.Data.Common/src/System/Data/Common/DataAdapter.cs#L43
            GC.ReRegisterForFinalize(this);
        }

        public override bool ReturnProviderSpecificTypes
        {
            get => _innerAdapter.ReturnProviderSpecificTypes;
            set => _innerAdapter.ReturnProviderSpecificTypes = value;
        }

        public override int UpdateBatchSize
        {
            get => _innerAdapter.UpdateBatchSize;
            set => _innerAdapter.UpdateBatchSize = value;
        }

        public override int Fill(DataSet dataSet)
            => ExecuteWithTrace(() => _innerAdapter.Fill(dataSet));

        public override DataTable[] FillSchema(DataSet dataSet, SchemaType schemaType)
            => ExecuteWithTrace(() => _innerAdapter.FillSchema(dataSet, schemaType));

        public override IDataParameter[] GetFillParameters() => _innerAdapter.GetFillParameters();

        /* Use the inherited methods to report the wrapper's FillLoadOption state.
           FillLoadOption is set on the wrapper and copied to the inner adapter only
           before an operation, so the inner adapter may report a stale state.
           For example, after setting FillLoadOption to Upsert, the inner adapter
           could still report that FillLoadOption has not been set.
           ShouldSerializeAcceptChangesDuringFill also depends on whether
           FillLoadOption was explicitly set, not just on AcceptChangesDuringFill.
        public override bool ShouldSerializeAcceptChangesDuringFill() => _innerAdapter.ShouldSerializeAcceptChangesDuringFill();

        public override bool ShouldSerializeFillLoadOption() => _innerAdapter.ShouldSerializeFillLoadOption();
        */

        //public override string ToString() => _innerAdapter.ToString();

        private RowUpdateEventProxy<RowUpdatingEventArgs>? _updateRowUpdating;
        private RowUpdateEventProxy<RowUpdatedEventArgs>? _updateRowUpdated;

        public override int Update(DataSet dataSet)
        {
            static DbCommand? GetInnerCommand(DbCommand? command)
                => (command as TracingCommand)?.GetInnerCommand() ?? command;

            _info.Used();
            CopySettingsToInnerAdapter();
            // Command builders use the select command's schema to generate update commands.
            _innerAdapter.SelectCommand = GetInnerCommand(SelectCommand);
            _innerAdapter.InsertCommand = GetInnerCommand(InsertCommand);
            _innerAdapter.UpdateCommand = GetInnerCommand(UpdateCommand);
            _innerAdapter.DeleteCommand = GetInnerCommand(DeleteCommand);

            // バッチ実行では、 RowUpdating は行ごとに発生するがバッチに追加するだけで、実行と RowUpdated はバッチごとに 1 回になる。
            // 行ごとに開始と終了を対応付ける以下の通知が成り立たず、終了のない開始の通知だけが出てしまうため、トレースの対象外とする。
            if (_innerAdapter.UpdateBatchSize != 1)
                return _innerAdapter.Update(dataSet);

            CommandExecutionInfo? pending = null;
            DataRow? pendingRow = null;
            var commandInfos = new Dictionary<IDbCommand, CommandInfo>();
            var caller = CallerMethodResolver.GetCallerMethod(2, _context);
            CommandExecutionInfo CreateExecutionInfo(RowUpdatingEventArgs e, DbCommand command)
            {
                var statementCommand = e.StatementType switch
                {
                    StatementType.Insert => InsertCommand,
                    StatementType.Update => UpdateCommand,
                    StatementType.Delete => DeleteCommand,
                    _ => null,
                };
                if (statementCommand is TracingCommand tracingCommand && tracingCommand.Wraps(command))
                    return tracingCommand.CreateExecutionInfo(nameof(Update), caller);

                // アダプターに設定されたコマンドは上で処理済みのため、ここに来るのはラッパーのないコマンド（内部の CommandBuilder が作ったものなど）だけである。
                // それらのコマンドは SelectCommand の接続とトランザクションを引き継いでいるため、 SelectCommand から情報を取得する。
                if (!commandInfos.TryGetValue(command, out var commandInfo))
                {
                    commandInfo = new CommandInfo(_context);
                    commandInfos.Add(command, commandInfo);
                }
                var selectCommand = SelectCommand as TracingCommand;
                var connectionInfo = selectCommand?.Connection is TracingConnection connection && connection.InnerConnection == command.Connection
                    ? connection.Info : null;
                var transactionInfo = selectCommand?.Transaction is TracingTransaction transaction && transaction.InnerTransaction == command.Transaction
                    ? transaction.Info : null;
                return new CommandExecutionInfo(commandInfo, connectionInfo, transactionInfo, command.CommandText, command.CommandType,
                    command.Parameters, nameof(Update), caller, _context, _context.StopwatchFactory());
            }
            void TraceRowUpdating(RowUpdatingEventArgs e)
            {
                pending?.Dispose();
                pending = null;
                pendingRow = null;
                if (e.Status != UpdateStatus.Continue || e.Command is not DbCommand command)
                    return;

                var info = CreateExecutionInfo(e, command);
                try
                {
                    _traceHandler.NotifyCommandExecuting(info);
                    pending = info;
                    pendingRow = e.Row;
                }
                catch
                {
                    info.Dispose();
                    throw;
                }
            }
            void TraceRowUpdated(RowUpdatedEventArgs e)
            {
                if (pending is null || !ReferenceEquals(pendingRow, e.Row))
                    return;
                var info = pending;
                pending = null;
                pendingRow = null;
                try
                {
                    if (e.Errors is not null)
                    {
                        _traceHandler.NotifyCommandException(info, e.Errors);
                    }
                    else
                    {
                        info.RecordsAffected = e.RecordsAffected;
                        _traceHandler.NotifyCommandExecuted(info);
                    }
                }
                finally
                {
                    info.Dispose();
                }
            }

            var updating = _updateRowUpdating ??= new RowUpdateEventProxy<RowUpdatingEventArgs>(_innerAdapter, nameof(RowUpdating));
            var updated = _updateRowUpdated ??= new RowUpdateEventProxy<RowUpdatedEventArgs>(_innerAdapter, nameof(RowUpdated));
            if (!updating.IsAvailable || !updated.IsAvailable)
                return _innerAdapter.Update(dataSet);

            // The callbacks capture per-Update state, including caller and pending.
            // Reusing an earlier callback would reference the previous Update's state.
            updating.AddEventHandler(TraceRowUpdating);
            updated.AddEventHandler(TraceRowUpdated);
            try
            {
                return _innerAdapter.Update(dataSet);
            }
            finally
            {
                pending?.Dispose();
                updated.RemoveEventHandler();
                updating.RemoveEventHandler();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _innerAdapter.FillError -= InnerAdapter_FillError;
                _innerAdapter.Dispose();
            }

            base.Dispose(disposing);

            if (disposing)
            {
                // dispose check
                GC.SuppressFinalize(this);
                // finalizer で例外を発生させるとプロセスが終了するため、 unused は disposing の時のみ通知するようにする。
                if (!_info.IsUsed)
                    _traceHandler.OnUnusedObjectDetected(_info);
            }
        }

        //

        internal DbDataAdapter GetInnerDataAdapter()
        {
            _info.Used();
            return _innerAdapter;
        }

        private T ExecuteWithTrace<T>(Func<T> innerAdapterMethod, [CallerMemberName] string methodName = "")
        {
            _info.Used();
            CopySettingsToInnerAdapter();
            var command = SelectCommand;
            if (command is TracingCommand tracingCommand)
            {
                _innerAdapter.SelectCommand = tracingCommand.GetInnerCommand();
                using var _ = tracingCommand.BeginExecution(out var info, methodName);
                T result;
                try
                {
                    result = innerAdapterMethod();
                }
                catch (Exception ex)
                {
                    _traceHandler.NotifyCommandException(info, ex);
                    throw;
                }
                _traceHandler.NotifyCommandExecuted(info);
                return result;
            }
            else
            {
                _innerAdapter.SelectCommand = command;
                return innerAdapterMethod();
            }
        }

        private void CopySettingsToInnerAdapter()
        {
            _innerAdapter.AcceptChangesDuringFill = AcceptChangesDuringFill;
            _innerAdapter.AcceptChangesDuringUpdate = AcceptChangesDuringUpdate;
            _innerAdapter.ContinueUpdateOnError = ContinueUpdateOnError;
            _innerAdapter.MissingMappingAction = MissingMappingAction;
            _innerAdapter.MissingSchemaAction = MissingSchemaAction;
            if (base.ShouldSerializeFillLoadOption())
                _innerAdapter.FillLoadOption = FillLoadOption;
            else
                _innerAdapter.ResetFillLoadOption();

            var innerTableMappings = _innerAdapter.TableMappings;
            innerTableMappings.Clear();
            foreach (ICloneable mapping in TableMappings)
                innerTableMappings.Add(mapping.Clone());
        }

        private void InnerAdapter_FillError(object? sender, FillErrorEventArgs e) => OnFillError(e);

        // unused check
        // innerAdapter を呼び出したもの以外は base の DbDataAdapter に直接処理されるため、 override して Used のみ実施しておく。

        protected override int Update(DataRow[] dataRows, DataTableMapping tableMapping)
        {
            _info.Used();
            // DataRowState.Added のみ、などの場合もすべて使用済にする。
            (InsertCommand as TracingCommand)?.Used();
            (UpdateCommand as TracingCommand)?.Used();
            (DeleteCommand as TracingCommand)?.Used();

            return base.Update(dataRows, tableMapping);
        }

        // https://github.com/dotnet/runtime/blob/main/src/libraries/System.Data.Common/src/System/Data/Common/DbDataAdapter.cs#L421
        // 以下の 2 つが FillSchemaInternal から最終的に呼ばれる。
        protected override DataTable? FillSchema(DataTable dataTable, SchemaType schemaType, IDataReader dataReader)
        {
            _info.Used();
            return base.FillSchema(dataTable, schemaType, dataReader);
        }

        protected override DataTable[] FillSchema(DataSet dataSet, SchemaType schemaType, string srcTable, IDataReader dataReader)
        {
            _info.Used();
            return base.FillSchema(dataSet, schemaType, srcTable, dataReader);
        }

        // RowUpdating, RowUpdated

        private static readonly object s_eventRowUpdating = new();
        private static readonly object s_eventRowUpdated = new();

        private RowUpdateEventProxy<RowUpdatingEventArgs>? _rowUpdatingProxy;
        private RowUpdateEventProxy<RowUpdatedEventArgs>? _rowUpdatedProxy;

        public event EventHandler<RowUpdatingEventArgs> RowUpdating
        {
            add
            {
                if (_rowUpdatingProxy is null)
                {
                    _rowUpdatingProxy = new RowUpdateEventProxy<RowUpdatingEventArgs>(_innerAdapter, nameof(RowUpdating));
                    _rowUpdatingProxy.AddEventHandler(OnRowUpdating);
                }
                Events.AddHandler(s_eventRowUpdating, value);
            }
            remove => Events.RemoveHandler(s_eventRowUpdating, value);
        }

        public event EventHandler<RowUpdatedEventArgs> RowUpdated
        {
            add
            {
                if (_rowUpdatedProxy is null)
                {
                    _rowUpdatedProxy = new RowUpdateEventProxy<RowUpdatedEventArgs>(_innerAdapter, nameof(RowUpdated));
                    _rowUpdatedProxy.AddEventHandler(OnRowUpdated);
                }
                Events.AddHandler(s_eventRowUpdated, value);
            }
            remove => Events.RemoveHandler(s_eventRowUpdated, value);
        }

        protected override void OnRowUpdated(RowUpdatedEventArgs value)
            => ((EventHandler<RowUpdatedEventArgs>?)Events[s_eventRowUpdated])?.Invoke(this, value);
        protected override void OnRowUpdating(RowUpdatingEventArgs value)
            => ((EventHandler<RowUpdatingEventArgs>?)Events[s_eventRowUpdating])?.Invoke(this, value);

        protected override RowUpdatingEventArgs CreateRowUpdatingEvent(DataRow dataRow, IDbCommand? command, StatementType statementType, DataTableMapping tableMapping)
            => new TracingRowUpdatingEventArgs(dataRow, command, statementType, tableMapping);
        protected override RowUpdatedEventArgs CreateRowUpdatedEvent(DataRow dataRow, IDbCommand? command, StatementType statementType, DataTableMapping tableMapping)
            => new TracingRowUpdatedEventArgs(dataRow, command, statementType, tableMapping);

        private sealed class RowUpdateEventProxy<TEventArgs>
            where TEventArgs : EventArgs
        {
            private readonly DbDataAdapter _innerAdapter;
            private readonly EventInfo? _eventInfo;
            private readonly Delegate? _innerAdapterHandler;
            private Action<TEventArgs>? _callback;

            public RowUpdateEventProxy(DbDataAdapter innerAdapter, string eventName)
            {
                _innerAdapter = innerAdapter;
                _eventInfo = innerAdapter.GetType().GetEvent(eventName);
                if (_eventInfo is not null)
                {
                    var eventHandler = typeof(RowUpdateEventProxy<TEventArgs>).GetMethod(nameof(OnRowUpdateEvent), BindingFlags.NonPublic | BindingFlags.Instance)!;
                    _innerAdapterHandler = CreateEventProxy(_eventInfo, eventHandler);
                }
            }

            public bool IsAvailable => _eventInfo is not null;

            public void AddEventHandler(Action<TEventArgs> callback)
            {
                _callback = callback;
                _eventInfo?.AddEventHandler(_innerAdapter, _innerAdapterHandler);
            }

            public void RemoveEventHandler()
            {
                _callback = null;
                _eventInfo?.RemoveEventHandler(_innerAdapter, _innerAdapterHandler);
            }

            private void OnRowUpdateEvent(object _, TEventArgs e) => _callback?.Invoke(e);

            // https://jonnybekkum.wordpress.com/2012/02/19/how-to-c-connect-to-dynamic-event/
            private Delegate CreateEventProxy(EventInfo evt, MethodInfo handler)
            {
                var instanceExpr = Expression.Constant(this);
                var handlerType = evt.EventHandlerType!;
                var eventParams = handlerType.GetMethod("Invoke")!.GetParameters();
                var parameters = new ParameterExpression[2];
                parameters[0] = Expression.Parameter(eventParams[0].ParameterType, "sender");
                parameters[1] = Expression.Parameter(eventParams[1].ParameterType, "e");
                var body = Expression.Call(instanceExpr, handler, parameters[0], parameters[1]);
                var lambda = Expression.Lambda(body, parameters);
                return Delegate.CreateDelegate(handlerType, lambda.Compile(), "Invoke");
            }
        }

        // dispose check
        ~TracingDataAdapter() => DataAccessTraceHandler.NotifyDisposeLeak(_traceHandler, _info);
    }

    internal sealed class TracingRowUpdatingEventArgs(DataRow row, IDbCommand? command, StatementType statementType, DataTableMapping tableMapping)
        : RowUpdatingEventArgs(row, command, statementType, tableMapping)
    { }

    internal sealed class TracingRowUpdatedEventArgs(DataRow row, IDbCommand? command, StatementType statementType, DataTableMapping tableMapping)
        : RowUpdatedEventArgs(row, command, statementType, tableMapping)
    { }
}
