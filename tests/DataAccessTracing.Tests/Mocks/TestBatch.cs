#if LIBRARY_NET
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace DataAccessTracing.Tests.Mocks
{
    internal sealed class TestBatch : DbBatch
    {
        private readonly TestBatchCommandCollection _commands = [];
        public override int Timeout { get; set; }
        public Action<DbConnection?>? SettingConnection { get; set; }
        protected override DbConnection? DbConnection
        {
            get;
            set
            {
                SettingConnection?.Invoke(value);
                field = value;
            }
        }
        public Action<DbTransaction?>? SettingTransaction { get; set; }
        protected override DbTransaction? DbTransaction
        {
            get;
            set
            {
                SettingTransaction?.Invoke(value);
                field = value;
            }
        }
        protected override DbBatchCommandCollection DbBatchCommands => _commands;
        protected override DbBatchCommand CreateDbBatchCommand() => new TestBatchCommand();

        public int NonQueryResult { get; set; }
        public object? ScalarResult { get; set; }
        public Action? ExecuteAction { get; set; }
        public Exception? Exception { get; set; }
        public int ExecutionCount { get; private set; }
        public CommandBehavior ReaderBehavior { get; private set; }
        public CancellationToken CancellationToken { get; private set; }
        public int CancelCount { get; private set; }
        public int PrepareCount { get; private set; }
        public bool IsDisposed { get; private set; }
        public bool IsDisposedAsync { get; private set; }

        public override void Cancel() => CancelCount++;
        public override void Prepare() => PrepareCount++;
        public override Task PrepareAsync(CancellationToken cancellationToken = default)
        {
            CancellationToken = cancellationToken;
            PrepareCount++;
            return Task.CompletedTask;
        }

        private void Execute(CancellationToken token = default)
        {
            ExecutionCount++;
            CancellationToken = token;
            token.ThrowIfCancellationRequested();
            ExecuteAction?.Invoke();
            if (Exception is not null)
                throw Exception;
        }

        public override int ExecuteNonQuery()
        {
            Execute();
            return NonQueryResult;
        }

        public override object? ExecuteScalar()
        {
            Execute();
            return ScalarResult;
        }

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            ReaderBehavior = behavior;
            Execute();
            return CreateReader();
        }

        public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken = default)
        {
            Execute(cancellationToken);
            return Task.FromResult(NonQueryResult);
        }

        public override Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken = default)
        {
            Execute(cancellationToken);
            return Task.FromResult(ScalarResult);
        }

        protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken)
        {
            ReaderBehavior = behavior;
            Execute(cancellationToken);
            if (DelaysExecuteReaderAsync)
                await Task.Delay(10, cancellationToken).ConfigureAwait(false);
            return CreateReader();
        }

        // true の場合、ExecuteReaderAsync は中断してから完了する (再開後は呼び出し元のフレームがスタックにない)。
        // 中断すると、再開後の続きの処理がタイマーのスレッド上で実行され、GC の時点でも MoveNext のフレームが残ってオブジェクトが回収されない。
        // ファイナライザーで漏れを検出するテストが失敗するため、既定では中断しない。
        public bool DelaysExecuteReaderAsync { get; set; }

        // 最後に作成した DataReader。破棄されたかどうかの確認に使用する。
        public DbDataReader? LastReader { get; private set; }

        // 作成する DataReader の Dispose 時に throw する例外。
        public Exception? ReaderDisposeException { get; set; }

        private DbDataReader CreateReader()
        {
            using var table = new DataTable();
            if (ReaderDisposeException is null && Connection is not TestConnection)
                return LastReader = table.CreateDataReader();
            return LastReader = new TestDataReader(table.CreateDataReader(), Connection as TestConnection, ReaderBehavior) { DisposeException = ReaderDisposeException };
        }

        public override void Dispose() => IsDisposed = true;
        public override ValueTask DisposeAsync()
        {
            IsDisposedAsync = true;
            return ValueTask.CompletedTask;
        }
    }

    internal sealed class TestBatchCommand : DbBatchCommand
    {
        [AllowNull]
        public override string CommandText { get; set; } = "";
        public override CommandType CommandType { get; set; } = CommandType.Text;
        public int AffectedRows { get; set; }
        public override int RecordsAffected => AffectedRows;
        protected override DbParameterCollection DbParameterCollection { get; } = new TestParameterCollection();
    }

    internal sealed class TestBatchCommandCollection : DbBatchCommandCollection
    {
        private readonly List<DbBatchCommand> _commands = [];
        public override int Count => _commands.Count;
        public override bool IsReadOnly => false;
        public override void Add(DbBatchCommand item) => _commands.Add(item);
        public override void Clear() => _commands.Clear();
        public override bool Contains(DbBatchCommand item) => _commands.Contains(item);
        public override void CopyTo(DbBatchCommand[] array, int arrayIndex) => _commands.CopyTo(array, arrayIndex);
        public override IEnumerator<DbBatchCommand> GetEnumerator() => _commands.GetEnumerator();
        public override int IndexOf(DbBatchCommand item) => _commands.IndexOf(item);
        public override void Insert(int index, DbBatchCommand item) => _commands.Insert(index, item);
        public override bool Remove(DbBatchCommand item) => _commands.Remove(item);
        public override void RemoveAt(int index) => _commands.RemoveAt(index);
        protected override DbBatchCommand GetBatchCommand(int index) => _commands[index];
        protected override void SetBatchCommand(int index, DbBatchCommand batchCommand) => _commands[index] = batchCommand;
    }
}
#endif
