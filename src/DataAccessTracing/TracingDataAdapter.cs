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
        private readonly DataAdapterInfo _info;

        internal TracingDataAdapter(DbDataAdapter innerAdapter, TracingContext context)
        {
            _innerAdapter = innerAdapter;
            _traceHandler = context.TraceHandler;
            _info = new(context);

            _innerAdapter.FillError += InnerAdapter_FillError;

            // ????
            // https://github.com/dotnet/runtime/blob/main/src/libraries/System.Data.Common/src/System/Data/Common/DataAdapter.cs#L43
            GC.ReRegisterForFinalize(this);
        }

        // for Test
        internal TracingDataAdapter(DbDataAdapter innerAdapter, DataAccessTraceHandler traceHandler)
            : this(innerAdapter, new TracingContext(traceHandler, false))
        { }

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

        public override int Update(DataSet dataSet)
        {
            _info.Used();
            CopySettingsToInnerAdapter();
            _innerAdapter.InsertCommand = GetInnerCommand(InsertCommand);
            _innerAdapter.UpdateCommand = GetInnerCommand(UpdateCommand);
            _innerAdapter.DeleteCommand = GetInnerCommand(DeleteCommand);

            return _innerAdapter.Update(dataSet);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _innerAdapter.FillError -= InnerAdapter_FillError;
                _innerAdapter.Dispose();
            }

            base.Dispose(disposing);

            // dispose check
            if (disposing)
                GC.SuppressFinalize(this);
            if (!_info.IsUsed)
                _traceHandler.OnUnusedObjectDetected(_info);
        }

        private static DbCommand? GetInnerCommand(DbCommand? command)
            => (command as TracingCommand)?.GetInnerCommand() ?? command;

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
                    info.Exception = ex;
                    _traceHandler.OnCommandException(info);
                    throw;
                }
                info.End();
                _traceHandler.OnCommandExecuted(info);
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

        private RowUpdateEventProxy<RowUpdatingEventArgs>? _rowUpdating;
        public event EventHandler<RowUpdatingEventArgs> RowUpdating
        {
            add => (_rowUpdating ??= new RowUpdateEventProxy<RowUpdatingEventArgs>(Events, _innerAdapter, nameof(RowUpdating))).AddHandler(value);
            remove => _rowUpdating?.RemoveHandler(value);
        }

        protected override void OnRowUpdating(RowUpdatingEventArgs value)
            => _rowUpdating?.RaiseRowUpdateEvent(this, value);

        private RowUpdateEventProxy<RowUpdatedEventArgs>? _rowUpdated;
        public event EventHandler<RowUpdatedEventArgs> RowUpdated
        {
            add => (_rowUpdated ??= new RowUpdateEventProxy<RowUpdatedEventArgs>(Events, _innerAdapter, nameof(RowUpdated))).AddHandler(value);
            remove => _rowUpdated?.RemoveHandler(value);
        }

        protected override void OnRowUpdated(RowUpdatedEventArgs value)
            => _rowUpdated?.RaiseRowUpdateEvent(this, value);

        private sealed class RowUpdateEventProxy<TEventArgs>
            where TEventArgs : EventArgs
        {
            private readonly EventHandlerList _events;

            public RowUpdateEventProxy(EventHandlerList events, DbDataAdapter innerAdapter, string eventName)
            {
                _events = events;
                var eventInfo = innerAdapter.GetType().GetEvent(eventName) ?? throw new NotSupportedException($"No {eventName} event.");
                var handler = typeof(RowUpdateEventProxy<TEventArgs>).GetMethod(nameof(RaiseRowUpdateEvent))!;
                var rowUpdateEventHandler = CreateEventProxy(eventInfo, handler);
                eventInfo.AddEventHandler(innerAdapter, rowUpdateEventHandler);
            }

            public void AddHandler(EventHandler<TEventArgs> handler)
                => _events.AddHandler(this, handler);

            public void RemoveHandler(EventHandler<TEventArgs> handler)
                => _events.RemoveHandler(this, handler);

            public void RaiseRowUpdateEvent(object sender, TEventArgs e)
                => ((EventHandler<TEventArgs>?)_events[this])?.Invoke(sender, e);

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
        ~TracingDataAdapter()
        {
            try
            {
                _traceHandler.OnDisposeLeakDetected(_info);
            }
            catch { }
        }
    }
}
