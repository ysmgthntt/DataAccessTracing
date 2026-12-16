using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Tests.Mocks
{
    internal sealed class TestTraceHandler : DataAccessTraceHandler
    {
        public Action<ConnectionInfo>? ConnectionOpened;
        protected internal override void OnConnectionOpened(ConnectionInfo info) => ConnectionOpened!(info);

        public Action<ConnectionInfo>? ConnectionClosed;
        protected internal override void OnConnectionClosed(ConnectionInfo info) => ConnectionClosed!(info);

        public Action<TransactionInfo>? BeginTransaction;
        protected internal override void OnBeginTransaction(TransactionInfo info) => BeginTransaction!(info);

        public Action<TransactionInfo>? CommitTransaction;
        protected internal override void OnCommitTransaction(TransactionInfo info) => CommitTransaction!(info);

        public Action<TransactionInfo>? RollbackTransaction;
        protected internal override void OnRollbackTransaction(TransactionInfo info) => RollbackTransaction!(info);

        public Action<CommandExecutionInfo>? CommandExecuting;
        protected override void OnCommandExecuting(CommandExecutionInfo info) => CommandExecuting!(info);

        public Action<CommandExecutionInfo>? CommandExecuted;
        protected override void OnCommandExecuted(CommandExecutionInfo info) => CommandExecuted!(info);

        public Action<CommandExecutionInfo> CommandException = (_) => { };
        protected override void OnCommandException(CommandExecutionInfo info) => CommandException!(info);

        public Action<DataReaderInfo>? DataReaderClosed;
        protected internal override void OnDataReaderClosed(DataReaderInfo info) => DataReaderClosed!(info);

        //

        public Action<DbObjectInfo> UnusedObjectDetected = (_) => { };
        protected internal override void OnUnusedObjectDetected(DbObjectInfo info) => UnusedObjectDetected(info);

        public Action<DbObjectInfo>? DisposeLeakDetected;
        protected override void OnDisposeLeakDetected(DbObjectInfo info) => DisposeLeakDetected!(info);

        public Action<ConnectionInfo>? LongOpenConnectionDetected;
        protected internal override void OnLongOpenConnectionDetected(ConnectionInfo info) => LongOpenConnectionDetected!(info);

        public Action<TransactionInfo>? LongRunningTransactionDetected;
        protected internal override void OnLongRunningTransactionDetected(TransactionInfo info) => LongRunningTransactionDetected!(info);

        public Action<TransactionInfo> UncompletedTransactionDetected = (_) => { };
        protected internal override void OnUncompletedTransactionDetected(TransactionInfo info) => UncompletedTransactionDetected(info);

        public Action<ConnectionInfo, int>? TooManyOpenConnectionsDetected;
        protected internal override void OnTooManyOpenConnectionsDetected(ConnectionInfo info, int openConnectionCount) => TooManyOpenConnectionsDetected!(info, openConnectionCount);

        public Action<InvalidParameterDetails>? InvalidParameterDetected;
        protected internal override void OnInvalidParameterDetected(InvalidParameterDetails details) => InvalidParameterDetected!(details);

        public Action<ProblematicCommandTextDetails>? ProblematicCommandTextDetected;
        internal override void OnProblematicCommandTextDetected(ProblematicCommandTextDetails details) => ProblematicCommandTextDetected!(details);

        public Action<RepeatedCommandDetails>? RepeatedCommandDetected;
        internal override void OnRepeatedCommandDetected(RepeatedCommandDetails details) => RepeatedCommandDetected!(details);

        public Action<LiteralInsteadOfParameterDetails>? LiteralInsteadOfParameterDetected;
        internal override void OnLiteralInsteadOfParameterDetected(LiteralInsteadOfParameterDetails details) => LiteralInsteadOfParameterDetected!(details);
    }
}
