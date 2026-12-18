using System.Data;
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;

namespace DataAccessTracing
{
    internal sealed partial class TracingDataAdapter
    {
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
    }

    internal sealed class TracingRowUpdatingEventArgs(DataRow row, IDbCommand? command, StatementType statementType, DataTableMapping tableMapping)
        : RowUpdatingEventArgs(row, command, statementType, tableMapping)
    { }

    internal sealed class TracingRowUpdatedEventArgs(DataRow row, IDbCommand? command, StatementType statementType, DataTableMapping tableMapping)
        : RowUpdatedEventArgs(row, command, statementType, tableMapping)
    { }
}
