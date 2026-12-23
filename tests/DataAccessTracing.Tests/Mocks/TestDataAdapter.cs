using System.Data;
using System.Data.Common;

namespace DataAccessTracing.Tests.Mocks
{
    internal class TestDataAdapter : DbDataAdapter
    {
        public bool IsDisposed { get; set; }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                IsDisposed = true;

            base.Dispose(disposing);
        }

        // 1 以外にするとバッチ更新になる。バッチ更新では、コマンドを実行せずに各行の更新件数を 1 とする。
        public override int UpdateBatchSize { get; set; } = 1;

        private int _batchCount;

        protected override void InitializeBatching() => _batchCount = 0;

        protected override int AddToBatch(IDbCommand command) => _batchCount++;

        protected override int ExecuteBatch() => _batchCount;

        protected override bool GetBatchedRecordsAffected(int commandIdentifier, out int recordsAffected, out Exception? error)
        {
            recordsAffected = 1;
            error = null;
            return true;
        }

        protected override void ClearBatch() => _batchCount = 0;

        protected override void TerminateBatching() => _batchCount = 0;

        protected override RowUpdatingEventArgs CreateRowUpdatingEvent(DataRow row, IDbCommand? command, StatementType statementType, DataTableMapping tableMapping)
            => new TestRowUpdatingEventArgs(row, command, statementType, tableMapping);

        protected override RowUpdatedEventArgs CreateRowUpdatedEvent(DataRow row, IDbCommand? command, StatementType statementType, DataTableMapping tableMapping)
            => new TestRowUpdatedEventArgs(row, command, statementType, tableMapping);

        protected override void OnRowUpdating(RowUpdatingEventArgs value)
            => ((TestRowUpdatingEventHandler?)Events[s_rowUpdatingEvent])?.Invoke(this, (TestRowUpdatingEventArgs)value);

        protected override void OnRowUpdated(RowUpdatedEventArgs value)
            => ((TestRowUpdatedEventHandler?)Events[s_rowUpdatedEvent])?.Invoke(this, (TestRowUpdatedEventArgs)value);

        private static readonly object s_rowUpdatingEvent = new();

        public event TestRowUpdatingEventHandler RowUpdating
        {
            add => Events.AddHandler(s_rowUpdatingEvent, value);
            remove => Events.RemoveHandler(s_rowUpdatingEvent, value);
        }

        private static readonly object s_rowUpdatedEvent = new();

        public event TestRowUpdatedEventHandler RowUpdated
        {
            add => Events.AddHandler(s_rowUpdatedEvent, value);
            remove => Events.RemoveHandler(s_rowUpdatedEvent, value);
        }

        public void RaiseRowUpdatingEvent(DataRow dataRow, IDbCommand? command, StatementType statementType, DataTableMapping tableMapping)
        {
            var handler = (TestRowUpdatingEventHandler?)Events[s_rowUpdatingEvent];
            handler?.Invoke(this, new TestRowUpdatingEventArgs(dataRow, command, statementType, tableMapping));
        }

        public void RaiseRowUpdatedEvent(DataRow dataRow, IDbCommand? command, StatementType statementType, DataTableMapping tableMapping)
        {
            var handler = (TestRowUpdatedEventHandler?)Events[s_rowUpdatedEvent];
            handler?.Invoke(this, new TestRowUpdatedEventArgs(dataRow, command, statementType, tableMapping));
        }
    }

    // Snowflake や ClickHouse などと同じく、 RowUpdating / RowUpdated のイベントがないアダプター。
    internal sealed class TestDataAdapterWithoutRowEvents : DbDataAdapter { }

    internal sealed class TestRowUpdatingEventArgs(DataRow dataRow, IDbCommand? command, StatementType statementType, DataTableMapping tableMapping)
        : RowUpdatingEventArgs(dataRow, command, statementType, tableMapping);

    internal sealed class TestRowUpdatedEventArgs(DataRow dataRow, IDbCommand? command, StatementType statementType, DataTableMapping tableMapping)
        : RowUpdatedEventArgs(dataRow, command, statementType, tableMapping);

    internal delegate void TestRowUpdatingEventHandler(object sender, TestRowUpdatingEventArgs e);
    internal delegate void TestRowUpdatedEventHandler(object sender, TestRowUpdatedEventArgs e);
}
