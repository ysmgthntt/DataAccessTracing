#if NET35
using System.Collections;
#endif
using System.Data;
using System.Data.Common;
using System.Reflection;
#if !NET35
using System.Runtime.CompilerServices;
#endif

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
            private static readonly MethodInfo s_onRowUpdateEvent =
                typeof(RowUpdateEventProxy<TEventArgs>).GetMethod(nameof(OnRowUpdateEvent), BindingFlags.NonPublic | BindingFlags.Instance)!;

#if !NET35
            // collectible なアセンブリのアンロードを妨げないよう、型を弱参照で持つ。
            private static readonly ConditionalWeakTable<Type, EventInfo?> s_eventCache = new();
#else
            private static readonly Hashtable s_eventCache = new();
            private static readonly object s_missingEvent = new();
#endif

            private readonly DbDataAdapter _innerAdapter;
            private readonly EventInfo? _eventInfo;
            private readonly Delegate? _innerAdapterHandler;
            private Action<TEventArgs>? _callback;

            public RowUpdateEventProxy(DbDataAdapter innerAdapter, string eventName)
            {
                _innerAdapter = innerAdapter;
                _eventInfo = GetEventInfo(innerAdapter.GetType(), eventName);
                if (_eventInfo is not null)
                    _innerAdapterHandler = Delegate.CreateDelegate(_eventInfo.EventHandlerType!, this, s_onRowUpdateEvent);
            }

            public bool IsAvailable => _eventInfo is not null;

            // 同じアダプターで入れ子に Update した場合に、終わった後で外側のコールバックに戻せるよう、それまでのコールバックを返す。
            // 購読は外側と共有する。入れ子でも購読すると、 1 回のイベントでコールバックが 2 回呼ばれる。
            public Action<TEventArgs>? AddEventHandler(Action<TEventArgs> callback)
            {
                Action<TEventArgs>? outerCallback = _callback;
                if (outerCallback is null)
                    _eventInfo?.AddEventHandler(_innerAdapter, _innerAdapterHandler);
                _callback = callback;
                return outerCallback;
            }

            // outerCallback には、 AddEventHandler の戻り値を指定する。
            public void RemoveEventHandler(Action<TEventArgs>? outerCallback)
            {
                _callback = outerCallback;
                if (outerCallback is null)
                    _eventInfo?.RemoveEventHandler(_innerAdapter, _innerAdapterHandler);
            }

            private void OnRowUpdateEvent(object _, TEventArgs e) => _callback?.Invoke(e);

            private static EventInfo? GetEventInfo(Type adapterType, string eventName)
            {
#if !NET35
                return s_eventCache.TryGetValue(adapterType, out EventInfo? cached) ? cached : AddEventInfo(adapterType, eventName);

                // クロージャーの割り当てを、キャッシュにない場合だけにするために分ける。
                static EventInfo? AddEventInfo(Type adapterType, string eventName)
                    => s_eventCache.GetValue(adapterType, type => type.GetEvent(eventName));
#else
                // s_missingEvent は EventInfo ではないため、 as で null になる。
                if (s_eventCache[adapterType] is { } cached)
                    return cached as EventInfo;
                EventInfo? eventInfo = adapterType.GetEvent(eventName);
                lock (s_eventCache)
                    s_eventCache[adapterType] = (object?)eventInfo ?? s_missingEvent;
                return eventInfo;
#endif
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
