using System.Data;
using System.Data.Common;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests.Mocks
{
    internal class TestTransaction(TestConnection connection, IsolationLevel isolationLevel) : DbTransaction
    {
        public override IsolationLevel IsolationLevel { get => isolationLevel; }

        protected override DbConnection? DbConnection
            => ReleasesConnectionOnCompletion && (_commit || _rollback || IsDisposed) ? null
            : connection ?? throw new ArgumentNullException(nameof(connection));

        // SqlClient のように、完了したら Connection を null にする。
        public bool ReleasesConnectionOnCompletion { get; set; }

        public Exception? CommitException { get; set; }

        public Exception? RollbackException { get; set; }

        private bool _commit;

        public override void Commit()
        {
            CheckAvailable();
            if (CommitException is not null)
                throw CommitException;
            _commit = true;
        }

        private bool _rollback;

        public override void Rollback()
        {
            CheckAvailable();
            if (RollbackException is not null)
                throw RollbackException;
            _rollback = true;
        }

#if LIBRARY_NET
        public override bool SupportsSavepoints => true;

        // セーブポイントの操作の記録。非同期版が同期版に転送されていないことを確認できるよう、同期版と区別して記録する。
        public List<string> SavepointOperations { get; } = [];

        // 非同期版のセーブポイントの操作で受け取ったキャンセルトークン。
        public List<CancellationToken> SavepointCancellationTokens { get; } = [];

        public override void Save(string savepointName) => SavepointOperations.Add($"Save {savepointName}");

        public override void Rollback(string savepointName) => SavepointOperations.Add($"Rollback {savepointName}");

        public override void Release(string savepointName) => SavepointOperations.Add($"Release {savepointName}");

        public override Task SaveAsync(string savepointName, CancellationToken cancellationToken = default)
            => RecordAsyncSavepointOperation($"SaveAsync {savepointName}", cancellationToken);

        public override Task RollbackAsync(string savepointName, CancellationToken cancellationToken = default)
            => RecordAsyncSavepointOperation($"RollbackAsync {savepointName}", cancellationToken);

        public override Task ReleaseAsync(string savepointName, CancellationToken cancellationToken = default)
            => RecordAsyncSavepointOperation($"ReleaseAsync {savepointName}", cancellationToken);

        private Task RecordAsyncSavepointOperation(string operation, CancellationToken cancellationToken)
        {
            SavepointOperations.Add(operation);
            SavepointCancellationTokens.Add(cancellationToken);
            return Task.CompletedTask;
        }
#endif

        public void CheckAvailable()
        {
            if (_commit)
                throw new InvalidOperationException();
            if (_rollback)
                throw new InvalidOperationException();
            if (IsDisposed)
                throw new InvalidOperationException();
        }

        public bool IsDisposed { get; set; }

        public Exception? DisposeException { get; set; }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                IsDisposed = true;

            base.Dispose(disposing);

            if (disposing && DisposeException is not null)
                throw DisposeException;
        }
    }

    internal sealed class DetachedTestTransaction(TestConnection connection) : TestTransaction(connection, IsolationLevel.Unspecified)
    {
        protected override DbConnection? DbConnection => null;
    }
}
#if NETFRAMEWORK
#pragma warning disable IDE0130
namespace System.Data.OracleClient
{
    internal sealed class OracleTransaction(TestConnection connection, IsolationLevel isolationLevel) : TestTransaction(connection, isolationLevel)
    {
        public override IsolationLevel IsolationLevel => throw new InvalidOperationException();
    }
}
#endif
