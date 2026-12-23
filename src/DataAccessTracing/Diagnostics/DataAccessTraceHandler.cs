using System.Reflection;
#if !NET35
using System.Runtime.CompilerServices;
#endif

namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides methods for handling database access tracing events.
    /// </summary>
    /// <remarks>
    /// Derive from this class and override the methods for the events you want to handle.
    /// An instance may be called from multiple threads at the same time, so overrides must be thread-safe.
    /// Unless stated otherwise, exceptions thrown by an override propagate to the caller of the database operation,
    /// even if the operation itself has succeeded.
    /// </remarks>
    public abstract class DataAccessTraceHandler
    {
        /// <summary>
        /// Called when a database connection is opened.
        /// </summary>
        /// <param name="info">Information about the connection.</param>
        protected internal virtual void OnConnectionOpened(ConnectionInfo info)
        {
        }

        /// <summary>
        /// Called when a database connection is closed.
        /// </summary>
        /// <param name="info">Information about the connection.</param>
        protected internal virtual void OnConnectionClosed(ConnectionInfo info)
        {
        }

        /// <summary>
        /// Called when a database transaction begins.
        /// </summary>
        /// <param name="info">Information about the transaction.</param>
        protected internal virtual void OnBeginTransaction(TransactionInfo info)
        {
        }

        /// <summary>
        /// Called when a database transaction is committed.
        /// </summary>
        /// <param name="info">Information about the transaction.</param>
        protected internal virtual void OnCommitTransaction(TransactionInfo info)
        {
        }

        /// <summary>
        /// Called when a database transaction is rolled back.
        /// </summary>
        /// <param name="info">Information about the transaction.</param>
        /// <remarks>
        /// Not called when the transaction is implicitly rolled back on dispose, or when rolling back to a savepoint.
        /// </remarks>
        protected internal virtual void OnRollbackTransaction(TransactionInfo info)
        {
        }

        /// <summary>
        /// Called immediately before a database command is executed.
        /// </summary>
        /// <param name="info">Information about the command execution.</param>
        /// <remarks>
        /// If this method, or a validation or detection method called after it such as <see cref="OnInvalidParameterDetected"/>, throws an exception,
        /// the command is not executed, and neither <see cref="OnCommandExecuted"/> nor <see cref="OnCommandException"/> is called.
        /// </remarks>
        protected virtual void OnCommandExecuting(CommandExecutionInfo info)
        {
        }

        /// <summary>
        /// Called after a database command has been executed successfully.
        /// </summary>
        /// <param name="info">Information about the command execution.</param>
        /// <remarks>
        /// For reader executions, this is called when the reader is returned, before it is read or closed.
        /// </remarks>
        protected virtual void OnCommandExecuted(CommandExecutionInfo info)
        {
        }

        /// <summary>
        /// Called when an exception occurs during command execution.
        /// </summary>
        /// <param name="info">Information about the command execution.</param>
        /// <remarks>
        /// When a batch fails, the default implementation of <c>OnBatchException</c> calls this method only for the first command,
        /// because the failed command cannot be identified. <see cref="CommandExecutionInfo.IsInBatch"/> is <see langword="true"/> in that case.
        /// Exceptions thrown by this method are ignored so that the original exception is propagated.
        /// </remarks>
        protected virtual void OnCommandException(CommandExecutionInfo info)
        {
        }

        /// <summary>
        /// Called when a data reader is closed or disposed.
        /// </summary>
        /// <param name="info">Information about the data reader.</param>
        protected internal virtual void OnDataReaderClosed(DataReaderInfo info)
        {
        }

        //

#if NET
        /// <summary>
        /// Called immediately before a database batch is executed.
        /// </summary>
        /// <param name="info">Information about the batch execution.</param>
        /// <remarks>
        /// The default implementation calls <see cref="OnCommandExecuting"/> for each command.
        /// Override this method to handle the batch as a whole instead.
        /// As with <see cref="OnCommandExecuting"/>, if an exception is thrown before the execution, the batch is not executed,
        /// and neither <see cref="OnBatchExecuted"/> nor <see cref="OnBatchException"/> is called.
        /// </remarks>
        protected virtual void OnBatchExecuting(BatchExecutionInfo info)
        {
            foreach (var executionInfo in info.CommandExecutions)
                OnCommandExecuting(executionInfo);
        }

        /// <summary>
        /// Called after a database batch has been executed successfully.
        /// </summary>
        /// <param name="info">Information about the batch execution.</param>
        /// <remarks>
        /// The default implementation calls <see cref="OnCommandExecuted"/> for each command.
        /// Override this method to handle the batch as a whole instead.
        /// For reader executions, this is called when the reader is returned, before it is read or closed.
        /// </remarks>
        protected virtual void OnBatchExecuted(BatchExecutionInfo info)
        {
            foreach (var executionInfo in info.CommandExecutions)
                OnCommandExecuted(executionInfo);
        }

        /// <summary>
        /// Called when an exception occurs during batch execution.
        /// </summary>
        /// <param name="info">Information about the batch execution, including the exception.</param>
        /// <remarks>
        /// The default implementation calls <see cref="OnCommandException"/> for the first command only.
        /// If the batch contains no commands, no command exception callback is invoked.
        /// Override this method to handle the batch exception directly.
        /// Exceptions thrown by this method are ignored so that the original exception is propagated.
        /// </remarks>
        protected virtual void OnBatchException(BatchExecutionInfo info)
        {
            // 代表で 1 つ目のコマンドの例外を通知する。
            if (info.CommandExecutions.Count > 0)
            {
                var executionInfo = info.CommandExecutions[0];
                executionInfo.Exception = info.Exception;
                OnCommandException(executionInfo);
            }
        }
#endif

        //

        /// <summary>
        /// Called when a database object is disposed without ever having been used.
        /// </summary>
        /// <param name="info">Information about the unused database object.</param>
        protected internal virtual void OnUnusedObjectDetected(DbObjectInfo info)
        {
        }

        /// <summary>
        /// Called when a database object that was not properly disposed is detected by its finalizer.
        /// </summary>
        /// <param name="info">Information about the database object.</param>
        /// <remarks>
        /// Called on the finalizer thread, so avoid blocking or lengthy work. Exceptions thrown by this method are ignored.
        /// </remarks>
        protected virtual void OnDisposeLeakDetected(DbObjectInfo info)
        {
        }

        /// <summary>
        /// Called when a database connection remains open longer than <see cref="DataAccessTracingOptions.LongOpenConnectionThreshold"/>.
        /// </summary>
        /// <param name="info">Information about the connection. <see cref="ConnectionInfo.Duration"/> is the elapsed time so far.</param>
        /// <remarks>
        /// Called at most once per open, on a thread pool thread, while the connection is still open.
        /// Exceptions thrown by this method are ignored.
        /// </remarks>
        protected internal virtual void OnLongOpenConnectionDetected(ConnectionInfo info)
        {
        }

        /// <summary>
        /// Called when a database transaction is not completed within <see cref="DataAccessTracingOptions.LongRunningTransactionThreshold"/>.
        /// </summary>
        /// <param name="info">Information about the transaction. <see cref="TransactionInfo.Duration"/> is the elapsed time so far.</param>
        /// <remarks>
        /// Called at most once per transaction, on a thread pool thread, while the transaction and its connection are still active.
        /// Not called for transactions begun outside the tracing connection. Exceptions thrown by this method are ignored.
        /// </remarks>
        protected internal virtual void OnLongRunningTransactionDetected(TransactionInfo info)
        {
        }

        /// <summary>
        /// Called when a database transaction is disposed without calling commit or rollback.
        /// </summary>
        /// <param name="info">Information about the transaction.</param>
        /// <remarks>
        /// <see cref="DefaultDataAccessTraceHandler"/> does not report this, since relying on dispose to roll back is a common pattern.
        /// Not called for transactions begun outside the tracing connection, or when the transaction is finalized without being disposed.
        /// If the transaction was also never used, <see cref="OnUnusedObjectDetected"/> is called as well.
        /// </remarks>
        protected internal virtual void OnUncompletedTransactionDetected(TransactionInfo info)
        {
        }

        /// <summary>
        /// Called when the number of simultaneously open connections reaches <see cref="DataAccessTracingOptions.OpenConnectionCountThreshold"/>.
        /// </summary>
        /// <param name="info">Information about the connection whose opening reached the threshold.</param>
        /// <param name="openConnectionCount">The number of open connections, including this one.</param>
        /// <remarks>
        /// Called after <see cref="OnConnectionOpened"/>. Connections are counted per tracing provider factory instance or independently created data source, not process-wide.
        /// Data sources created by a tracing factory share its count.
        /// Connections wrapped from objects set directly on a command, and connections used internally by data source commands, are not counted.
        /// </remarks>
        protected internal virtual void OnTooManyOpenConnectionsDetected(ConnectionInfo info, int openConnectionCount)
        {
        }

        /// <summary>
        /// Called when an invalid command parameter is detected.
        /// </summary>
        /// <param name="details">Details about the invalid parameter.</param>
        /// <remarks>
        /// This method is called only when parameter validation is enabled.
        /// </remarks>
        protected internal virtual void OnInvalidParameterDetected(InvalidParameterDetails details)
        {
        }

        /// <summary>
        /// Called when an issue is found in a command text.
        /// </summary>
        /// <param name="details">Details about the command text issue.</param>
        /// <remarks>
        /// This method is called only when <see cref="DataAccessTracingOptions.IsCommandTextValidationEnabled"/> is enabled.
        /// </remarks>
        // 実験中
        internal virtual void OnCommandTextIssueDetected(CommandTextIssueDetails details)
        {
        }

        /// <summary>
        /// Called when the same query has been executed <see cref="DataAccessTracingOptions.RepeatedQueryThreshold"/> times.
        /// </summary>
        /// <param name="details">Details about the repeated query.</param>
        /// <remarks>
        /// Called once per command shape and counting range, on the first execution whose count reaches or exceeds the executing command's threshold,
        /// after <see cref="OnCommandExecuting"/> and before the command is executed.
        /// Repeated executions of the same query often indicate an N+1 query problem.
        /// </remarks>
        // 実験中
        internal virtual void OnRepeatedQueryDetected(RepeatedQueryDetails details)
        {
        }

        /// <summary>
        /// Called when a command has the same shape as an earlier command, with literals replaced by placeholders, but different literal values.
        /// </summary>
        /// <param name="details">Details about the command.</param>
        /// <remarks>
        /// Called once per command shape, after <see cref="OnCommandExecuting"/> and before the command is executed,
        /// only when <see cref="DataAccessTracingOptions.IsUnparameterizedQueryDetectionEnabled"/> is enabled.
        /// Such commands, such as <c>WHERE Id = 1</c> and then <c>WHERE Id = 2</c>, suggest that values are embedded instead of passed as parameters.
        /// </remarks>
        // 実験中
        internal virtual void OnUnparameterizedQueryDetected(UnparameterizedQueryDetails details)
        {
        }

        /// <summary>
        /// Called when the library reports a diagnostic message.
        /// </summary>
        /// <param name="message">The diagnostic message.</param>
        /// <remarks>
        /// The base implementation does nothing. Override this method to handle diagnostic messages.
        /// Called only on the handler of <see cref="DataAccessTrace.DefaultOptions"/>, by <see cref="DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders"/>.
        /// </remarks>
        protected internal virtual void OnDiagnosticMessage(string message)
        {
        }

        //

#if !NET35
        // collectible なアセンブリのアンロードを妨げないよう、 MethodBase を弱参照で持つ ConditionalWeakTable にキャッシュする。
        private static readonly ConditionalWeakTable<MethodBase, string> s_fullMethodNameCache = new();
#endif

        /// <summary>
        /// Gets the method name formatted for tracing and diagnostic purposes.
        /// </summary>
        /// <param name="method">The method whose name is to be formatted.</param>
        /// <returns>
        /// The formatted method name, or the method name if its declaring type
        /// cannot be determined. Returns an empty string if <paramref name="method"/>
        /// is <see langword="null"/>.
        /// </returns>
        protected internal static string GetFullMethodName(MethodBase? method)
        {
            if (method is null)
                return "";
#if !NET35
            return s_fullMethodNameCache.GetValue(method, FormatFullMethodName);
#else
            return FormatFullMethodName(method);
#endif

            static string FormatFullMethodName(MethodBase target)
                => target.DeclaringType is null or { FullName: null or "" }
                    ? target.Name
                    : $"{target.DeclaringType.FullName}.{target.Name}";
        }

        // ---- ライブラリ内部から呼び出す ----

        // ハンドラーの処理時間を実行時間に含めないよう、通知の後にパラメーターの検証と計測の開始を行う。
        internal void NotifyCommandExecuting(CommandExecutionInfo info)
        {
            OnCommandExecuting(info);
            info.Begin();
        }

        internal void NotifyCommandExecuted(CommandExecutionInfo info)
        {
            info.End();
            OnCommandExecuted(info);
        }

        // 元の例外を上書きしないよう、ハンドラーで発生した例外は無視する。
        internal void NotifyCommandException(CommandExecutionInfo info, Exception exception)
        {
            info.Fail(exception);
            try
            {
                OnCommandException(info);
            }
            catch { }
        }

#if NET
        // NotifyCommandExecuting と同じく、通知の後にパラメーターの検証と計測の開始を行う。
        internal void NotifyBatchExecuting(BatchExecutionInfo info)
        {
            OnBatchExecuting(info);
            info.Begin();
        }

        internal void NotifyBatchExecuted(BatchExecutionInfo info)
        {
            info.End();
            OnBatchExecuted(info);
        }

        // 元の例外を上書きしないよう、ハンドラーで発生した例外は無視する。
        internal void NotifyBatchException(BatchExecutionInfo info, Exception exception)
        {
            info.Fail(exception);
            try
            {
                OnBatchException(info);
            }
            catch { }
        }
#endif

        // ファイナライザーから呼ばれる。ファイナライザーで例外が発生するとプロセスが終了するため、発生した例外は無視する。
        // コンストラクタの途中で例外が発生した場合もファイナライザーは呼ばれ、そのときは traceHandler が未設定 (null) のことがあるため、
        // インスタンスメソッドにせず、null の traceHandler も try の中で扱う。
        internal static void NotifyDisposeLeak(DataAccessTraceHandler? traceHandler, DbObjectInfo info)
        {
            try
            {
                traceHandler?.OnDisposeLeakDetected(info);
            }
            catch { }
        }
    }
}
