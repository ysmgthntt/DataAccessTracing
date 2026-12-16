using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Internal;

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

        /* GetFillParameters は override せず、ラッパーの SelectCommand のパラメーターを返す基底の実装を使う。
           内部のアダプターの SelectCommand は Fill / Update の直前にしか設定しないため、転送すると空や前回のコマンドのパラメーターが返る。
           DbDataAdapter の派生でこのメソッドを override するプロバイダーは見当たらない (SqlClient / Npgsql / Odbc / OleDb で確認)。
        public override IDataParameter[] GetFillParameters() => _innerAdapter.GetFillParameters();
        */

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
            _info.Used();
            CopyToInnerAdapterForUpdate();

            // The tracer holds per-Update state, including caller and the pending execution.
            // Reusing an earlier tracer would reference the previous Update's state.
            using var tracer = CreateRowUpdateTracer();
            return _innerAdapter.Update(dataSet);

            // トレースできない場合は null を返す。
            RowUpdateTracer? CreateRowUpdateTracer()
            {
                // バッチ実行では、 RowUpdating は行ごとに発生するがバッチに追加するだけで、実行と RowUpdated はバッチごとに 1 回になる。
                // 行ごとに開始と終了を対応付ける通知が成り立たず、終了のない開始の通知だけが出てしまうため、トレースの対象外とする。
                if (_innerAdapter.UpdateBatchSize != 1)
                    return null;

                var updating = _updateRowUpdating ??= new RowUpdateEventProxy<RowUpdatingEventArgs>(_innerAdapter, nameof(RowUpdating));
                var updated = _updateRowUpdated ??= new RowUpdateEventProxy<RowUpdatedEventArgs>(_innerAdapter, nameof(RowUpdated));
                // 内部のアダプターに RowUpdating / RowUpdated のイベントがない場合も、トレースできない。
                if (!updating.IsAvailable || !updated.IsAvailable)
                    return null;

                // 呼び出し元の取得は、トレースする場合だけ行う。このメソッドのフレームは、このアセンブリのものとして読み飛ばされる。
                return new RowUpdateTracer(this, CallerMethodResolver.GetCallerMethod(2, _context), updating, updated);
            }
        }

        // 1 回の Update で、行ごとの RowUpdating から RowUpdated までを 1 回のコマンドの実行として通知する。
        // 作成時に内部のアダプターのイベントを購読し、 Dispose で購読を解除する。
        private sealed class RowUpdateTracer : IDisposable
        {
            private readonly TracingDataAdapter _adapter;
            private readonly MethodBase? _caller;
            private readonly RowUpdateEventProxy<RowUpdatingEventArgs> _updating;
            private readonly RowUpdateEventProxy<RowUpdatedEventArgs> _updated;
            private readonly Dictionary<IDbCommand, CommandInfo> _commandInfos = [];
            private CommandExecutionInfo? _pending;
            private DataRow? _pendingRow;

            public RowUpdateTracer(TracingDataAdapter adapter, MethodBase? caller,
                RowUpdateEventProxy<RowUpdatingEventArgs> updating, RowUpdateEventProxy<RowUpdatedEventArgs> updated)
            {
                _adapter = adapter;
                _caller = caller;
                _updating = updating;
                _updated = updated;

                updating.AddEventHandler(OnRowUpdating);
                try
                {
                    updated.AddEventHandler(OnRowUpdated);
                }
                catch
                {
                    // コンストラクターで例外が発生すると Dispose が呼ばれないため、先に購読した RowUpdating をここで解除する。
                    updating.RemoveEventHandler();
                    throw;
                }
            }

            public void Dispose()
            {
                DisposePending();
                _updated.RemoveEventHandler();
                _updating.RemoveEventHandler();
            }

            private void OnRowUpdating(RowUpdatingEventArgs e)
            {
                CommandExecutionInfo CreateExecutionInfo(DbCommand command)
                {
                    var statementCommand = e.StatementType switch
                    {
                        StatementType.Insert => _adapter.InsertCommand,
                        StatementType.Update => _adapter.UpdateCommand,
                        StatementType.Delete => _adapter.DeleteCommand,
                        _ => null,
                    };
                    if (statementCommand is TracingCommand tracingCommand && tracingCommand.Wraps(command))
                        return tracingCommand.CreateExecutionInfo(nameof(Update), _caller, isQuery: false);

                    // アダプターに設定されたコマンドは上で処理済みのため、ここに来るのはラッパーのないコマンド（内部の CommandBuilder が作ったものなど）だけである。
                    // それらのコマンドは SelectCommand の接続とトランザクションを引き継いでいるため、 SelectCommand から情報を取得する。
                    var context = _adapter._context;
                    if (!_commandInfos.TryGetValue(command, out var commandInfo))
                    {
                        commandInfo = new CommandInfo(context);
                        _commandInfos.Add(command, commandInfo);
                    }
                    var selectCommand = _adapter.SelectCommand as TracingCommand;
                    var connectionInfo = selectCommand?.Connection is TracingConnection connection && connection.InnerConnection == command.Connection
                        ? connection.Info : null;
                    // 完了したトランザクションを除くため、 Transaction ではなく ActiveTransaction を使う。
                    var transactionInfo = selectCommand?.ActiveTransaction is TracingTransaction transaction && transaction.InnerTransaction == command.Transaction
                        ? transaction.Info : null;
                    return new CommandExecutionInfo(commandInfo, connectionInfo, transactionInfo, command.CommandText, command.CommandType,
                        command.Parameters, nameof(Update), _caller, context, context.StopwatchFactory());
                }

                DisposePending();
                if (e.Status != UpdateStatus.Continue || e.Command is not DbCommand command)
                    return;

                var info = CreateExecutionInfo(command);
                try
                {
                    _adapter._traceHandler.NotifyCommandExecuting(info);
                    _pending = info;
                    _pendingRow = e.Row;
                }
                catch
                {
                    info.Dispose();
                    throw;
                }
            }

            private void OnRowUpdated(RowUpdatedEventArgs e)
            {
                if (_pending is null || !ReferenceEquals(_pendingRow, e.Row))
                    return;
                var info = _pending;
                _pending = null;
                _pendingRow = null;
                try
                {
                    if (e.Errors is not null)
                    {
                        _adapter._traceHandler.NotifyCommandException(info, e.Errors);
                    }
                    else
                    {
                        info.RecordsAffected = e.RecordsAffected;
                        _adapter._traceHandler.NotifyCommandExecuted(info);
                    }
                }
                finally
                {
                    info.Dispose();
                }
            }

            // RowUpdated が対応して発生しなかった実行を破棄する。
            private void DisposePending()
            {
                _pending?.Dispose();
                _pending = null;
                _pendingRow = null;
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
                using var _ = tracingCommand.BeginExecution(out var info, isQuery: true, methodName);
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

        // Update を内部のアダプターで実行する前に、設定とコマンドを渡す。
        private void CopyToInnerAdapterForUpdate()
        {
            static DbCommand? GetInnerCommand(DbCommand? command)
                => (command as TracingCommand)?.GetInnerCommand() ?? command;

            CopySettingsToInnerAdapter();
            // Command builders use the select command's schema to generate update commands.
            _innerAdapter.SelectCommand = GetInnerCommand(SelectCommand);
            _innerAdapter.InsertCommand = GetInnerCommand(InsertCommand);
            _innerAdapter.UpdateCommand = GetInnerCommand(UpdateCommand);
            _innerAdapter.DeleteCommand = GetInnerCommand(DeleteCommand);
        }

        private void InnerAdapter_FillError(object? sender, FillErrorEventArgs e) => OnFillError(e);

        // unused check
        // innerAdapter を呼び出したもの以外は base の DbDataAdapter に直接処理されるため、 override して Used を実施しておく。
        // ただし Update(DataRow[], DataTableMapping) は、バッチ更新の場合は innerAdapter で実行する。

        // バッチ更新で内部のアダプターの Update(DataRow[], DataTableMapping) を呼ぶ手段。 protected のため、直接は呼べない。
#if NET
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(Update))]
        private static extern int UpdateInnerAdapter(DbDataAdapter adapter, DataRow[] dataRows, DataTableMapping tableMapping);
#else
        private Func<DataRow[], DataTableMapping, int>? _innerUpdateRows;
#endif

        protected override int Update(DataRow[] dataRows, DataTableMapping tableMapping)
        {
            _info.Used();
            // DataRowState.Added のみ、などの場合もすべて使用済にする。
            (InsertCommand as TracingCommand)?.Used();
            (UpdateCommand as TracingCommand)?.Used();
            (DeleteCommand as TracingCommand)?.Used();

            // Update(DataSet) 以外のオーバーロードも、バッチ更新は Update(DataSet) と同じく内部のアダプターで実行する（トレースの対象外）。
            // ラッパーはバッチ用のメソッド (InitializeBatching など) を実装していないため、基底の実装で実行すると NotSupportedException になる。
            if (UpdateBatchSize != 1)
            {
                CopyToInnerAdapterForUpdate();
#if NET
                return UpdateInnerAdapter(_innerAdapter, dataRows, tableMapping);
#else
                if (_innerUpdateRows is null)
                {
                    var method = typeof(DbDataAdapter).GetMethod(nameof(Update), BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(DataRow[]), typeof(DataTableMapping)], null)!;
                    _innerUpdateRows = (Func<DataRow[], DataTableMapping, int>)Delegate.CreateDelegate(typeof(Func<DataRow[], DataTableMapping, int>), _innerAdapter, method);
                }
                return _innerUpdateRows(dataRows, tableMapping);
#endif
            }

#if REPEATED_COMMAND_DETECTION
            // UpdatedRowSource が FirstReturnedRecord / Both の場合 (型付き DataSet の INSERT ...; SELECT ... など)、基底の Update は ExecuteReader を呼ぶ。
            // N+1 問題の検出でクエリとして数えないよう、 Update 中であることを示す。イベントハンドラーから入れ子で Update した場合のため、元の値に戻す。
            bool wasExecutingUpdate = TracingCommand.IsExecutingUpdate;
            TracingCommand.IsExecutingUpdate = true;
            try
            {
                return base.Update(dataRows, tableMapping);
            }
            finally
            {
                TracingCommand.IsExecutingUpdate = wasExecutingUpdate;
            }
#else
            return base.Update(dataRows, tableMapping);
#endif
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
