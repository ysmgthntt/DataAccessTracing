using System.Diagnostics;
using System.Text;

namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides a default implementation of <see cref="DataAccessTraceHandler"/>
    /// that outputs tracing information using <see cref="System.Diagnostics.Trace.WriteLine(string)"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="DataAccessTraceHandler.OnCommandExecuting(CommandExecutionInfo)"/> writes the command text with parameter values expanded, and
    /// <see cref="DataAccessTraceHandler.OnUnusedObjectDetected(DbObjectInfo)"/> writes the command text of an unused command, to <see cref="System.Diagnostics.Trace"/>.
    /// Parameter values whose names match <see cref="DataAccessTracingOptions.SensitiveParameterNameKeywords"/> are masked in the expanded command text.
    /// If the output may still expose sensitive or personal information, override those methods as needed to customize their handling.
    /// </remarks>
    // 実験中の機能を公開するときは、コマンドテキストを出力する OnRepeatedQueryDetected、 OnUnparameterizedQueryDetected、
    // OnCommandException / OnBatchException (TraceCommandExceptions が true の場合) も remarks に追記する。
    public class DefaultDataAccessTraceHandler : DataAccessTraceHandler
    {
#if NETFRAMEWORK
        /// <summary>
        /// Initializes a new instance of the <see cref="DefaultDataAccessTraceHandler"/> class.
        /// </summary>
        /// <remarks>
        /// The initial property values are read from the <c>defaultDataAccessTraceHandler</c> element
        /// of the <c>dataAccessTracing</c> section in the configuration file, if present.
        /// </remarks>
        public DefaultDataAccessTraceHandler() => Configuration.DataAccessTracingSection.ApplyConfiguration(this);
#endif

        /// <summary>
        /// Gets or sets a value indicating whether the exception and the command text are written to <see cref="System.Diagnostics.Trace"/> when a command or batch execution fails.
        /// </summary>
        /// <remarks>
        /// The command text is written by <see cref="CommandExecutionInfo.GetFormattedExpandedCommandText"/>,
        /// which is easier to read than the single-line text written by <see cref="OnCommandExecuting(CommandExecutionInfo)"/>.
        /// For a failed batch, all commands are written. This only controls the output of this class; <see cref="OnCommandException"/> is still called.
        /// The default is <see langword="false"/>.
        /// </remarks>
        // 実験中
        internal bool TraceCommandExceptions { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether an exception is thrown when a validation problem is detected.
        /// </summary>
        /// <remarks>
        /// When this is <see langword="false"/>, validation exceptions such as <see cref="InvalidParameterException"/> are not thrown;
        /// instead, the problem is only written to <see cref="System.Diagnostics.Trace"/> and command execution continues.
        /// The default is <see langword="true"/>. On .NET Framework, the default can be changed in the configuration file.
        /// </remarks>
        public bool ThrowOnValidationFailure { get; set; } = true;

#if COMMAND_TEXT_VALIDATION
        /// <summary>
        /// Gets or sets a value indicating whether an exception is thrown when a command text issue is detected.
        /// </summary>
        /// <remarks>
        /// <see cref="CommandTextIssueException"/> is thrown only when both this property and <see cref="ThrowOnValidationFailure"/> are <see langword="true"/>.
        /// Set this to <see langword="false"/> to only write command text issues to <see cref="System.Diagnostics.Trace"/> while invalid parameters still throw,
        /// such as when trying command text validation on existing code. The default is <see langword="true"/>.
        /// </remarks>
        // 実験中
        internal bool ThrowOnCommandTextIssue { get; set; } = true;
#endif

        /// <inheritdoc />
        protected internal override void OnConnectionOpened(ConnectionInfo info)
        {
            Trace.WriteLine($"Connection Opened Id: {info.ConnectionId}{FormatOpenMethod(info)}");
        }

        /// <inheritdoc />
        protected internal override void OnConnectionClosed(ConnectionInfo info)
        {
            Trace.WriteLine($"Connection Closed Id: {info.ConnectionId}, Duration: {info.Duration}");
        }

        /// <inheritdoc />
        protected internal override void OnBeginTransaction(TransactionInfo info)
        {
            Trace.WriteLine($"Begin Transaction Id: {info.Id}, Connection Id: {info.ConnectionInfo.ConnectionId}");
        }

        /// <inheritdoc />
        protected internal override void OnCommitTransaction(TransactionInfo info)
        {
            Trace.WriteLine($"Commit Transaction Id: {info.Id}, Connection Id: {info.ConnectionInfo.ConnectionId}, Duration: {info.Duration}");
        }

        /// <inheritdoc />
        protected internal override void OnRollbackTransaction(TransactionInfo info)
        {
            Trace.WriteLine($"Rollback Transaction Id: {info.Id}, Connection Id: {info.ConnectionInfo.ConnectionId}, Duration: {info.Duration}");
        }

        /// <inheritdoc />
        protected override void OnCommandExecuting(CommandExecutionInfo info)
        {
            var nl = Environment.NewLine;
            string caller = info.CallerMethod is null ? "" : $"Caller: {GetFullMethodName(info.CallerMethod)}, ";
            Trace.WriteLine($"[{info.ExecutionMethodName}]{nl}{info.GetParameterExpandedCommandText()}{nl}{caller}Execution Id: {info.ExecutionId}{FormatBatchId(info.BatchExecutionId)}");
        }

        /// <inheritdoc />
        protected override void OnCommandExecuted(CommandExecutionInfo info)
        {
            Trace.WriteLine($"Command Executed: {info.ExecutionMethodName}, Duration: {info.Duration}, RecordsAffected: {info.RecordsAffected}, Execution Id: {info.ExecutionId}{FormatBatchId(info.BatchExecutionId)}");
        }

        /// <inheritdoc />
        protected override void OnCommandException(CommandExecutionInfo info)
        {
            // 例外は呼び出し元に伝わるため、既定では出力しない。
            // 有効な場合は、どの SQL で失敗したかを読みやすく示すため、整形したコマンドテキストを例外と合わせて出力する。
            // バッチのコマンドは失敗したものを特定できず、 OnBatchException でバッチ全体を出力するため、ここでは出力しない。
            if (!TraceCommandExceptions || info.IsInBatch)
                return;

            var nl = Environment.NewLine;
            Trace.WriteLine($"Command Exception: {info.ExecutionMethodName}, {FormatException(info.Exception)}{nl}{info.GetFormattedExpandedCommandText()}{nl}Execution Id: {info.ExecutionId}");
        }

#if NET
        /// <inheritdoc />
        protected override void OnBatchException(BatchExecutionInfo info)
        {
            // 例外からは失敗したコマンドを特定できないため、先頭のコマンドを代表にせず、バッチのすべてのコマンドを出力する。
            if (TraceCommandExceptions)
            {
                var nl = Environment.NewLine;
                var sb = new StringBuilder();
                sb.Append(null, $"Batch Exception: {info.ExecutionMethodName}, {FormatException(info.Exception)}");
                foreach (var executionInfo in info.CommandExecutions)
                    sb.Append(null, $"{nl}{executionInfo.GetFormattedExpandedCommandText()}{nl}Execution Id: {executionInfo.ExecutionId}");
                sb.Append(null, $"{nl}Batch Id: {info.BatchExecutionId}");
                Trace.WriteLine(sb.ToString());
            }

            // 継承先で override された OnCommandException も、これまでどおり先頭のコマンドで呼ばれるようにする。
            base.OnBatchException(info);
        }
#endif

        /// <inheritdoc />
        protected internal override void OnDataReaderClosed(DataReaderInfo info)
        {
            Trace.WriteLine($"RowCount: {info.RowCount}, Execution Id: {info.ExecutionId}{FormatBatchId(info.BatchExecutionId)}");
        }

        //

        /// <inheritdoc />
        protected internal override void OnUnusedObjectDetected(DbObjectInfo info)
        {
            Trace.WriteLine($"Unused object detected {info.Kind} Id: {info.Id}, Creation Method: {GetFullMethodName(info.CreationMethod)}");
            if (info is CommandInfo { CommandText: not null and not "" } commandInfo)
                Trace.WriteLine($"CommandText: {commandInfo.CommandText}");
        }

        /// <inheritdoc />
        protected override void OnDisposeLeakDetected(DbObjectInfo info)
        {
            Trace.WriteLine($"Dispose leak detected {info.Kind} Id: {info.Id}, Creation Method: {GetFullMethodName(info.CreationMethod)}");
        }

        /// <inheritdoc />
        protected internal override void OnLongOpenConnectionDetected(ConnectionInfo info)
        {
            Trace.WriteLine($"Long open connection detected Id: {info.ConnectionId}, Duration: {info.Duration}{FormatOpenMethod(info)}, Creation Method: {GetFullMethodName(info.CreationMethod)}");
        }

        /// <inheritdoc />
        protected internal override void OnLongRunningTransactionDetected(TransactionInfo info)
        {
            Trace.WriteLine($"Long running transaction detected Id: {info.Id}, Connection Id: {info.ConnectionInfo.ConnectionId}, Duration: {info.Duration}, Creation Method: {GetFullMethodName(info.CreationMethod)}");
        }

        /// <inheritdoc />
        protected internal override void OnTooManyOpenConnectionsDetected(ConnectionInfo info, int openConnectionCount)
        {
            Trace.WriteLine($"Too many open connections detected Count: {openConnectionCount}, Id: {info.ConnectionId}{FormatOpenMethod(info)}, Creation Method: {GetFullMethodName(info.CreationMethod)}");
        }

        /// <inheritdoc />
        protected internal override void OnInvalidParameterDetected(InvalidParameterDetails details)
        {
            var info = details.ExecutionInfo;
            Trace.WriteLine($"Invalid parameter detected: {details.Reason}, CommandText hash: {info.CommandTextHash}, Execution Id: {info.ExecutionId}{FormatBatchId(info.BatchExecutionId)}{Environment.NewLine}{InvalidParameterException.CreateMessage(details)}");
            if (ThrowOnValidationFailure)
                throw new InvalidParameterException(details);
        }

#if COMMAND_TEXT_VALIDATION
        /// <inheritdoc />
        // 実験中
        internal override void OnCommandTextIssueDetected(CommandTextIssueDetails details)
        {
            var info = details.ExecutionInfo;
            Trace.WriteLine($"Command text issue detected: {details.Reason}, CommandText hash: {info.CommandTextHash}, Execution Id: {info.ExecutionId}{FormatBatchId(info.BatchExecutionId)}{Environment.NewLine}{CommandTextIssueException.CreateMessage(details)}");
            if (ThrowOnValidationFailure && ThrowOnCommandTextIssue)
                throw new CommandTextIssueException(details);
        }
#endif

#if REPEATED_QUERY_DETECTION
        /// <inheritdoc />
        // 実験中
        internal override void OnRepeatedQueryDetected(RepeatedQueryDetails details)
        {
            var info = details.ExecutionInfo;
            var scope = details.Scope;
            string scopeText = scope is null ? "" : scope.Name is null ? $", Scope: {scope.Id}" : $", Scope: {scope.Name} ({scope.Id})";
            Trace.WriteLine($"Repeated query detected Count: {details.ExecutionCount}, Distinct Value Sets: {details.DistinctValueSetCount}{scopeText}{FormatConnectionId(info)}, Execution Id: {info.ExecutionId}{FormatCaller(info)}{Environment.NewLine}{info.CommandText}");
        }
#endif

#if UNPARAMETERIZED_QUERY_DETECTION
        /// <inheritdoc />
        // 実験中
        internal override void OnUnparameterizedQueryDetected(UnparameterizedQueryDetails details)
        {
            // 実行をまたぐ検出で、意図して値を埋め込んでいる場合もあるため、 ThrowOnValidationFailure にかかわらず例外にしない。
            var info = details.ExecutionInfo;
            Trace.WriteLine($"Unparameterized query detected{FormatConnectionId(info)}, Execution Id: {info.ExecutionId}{FormatBatchId(info.BatchExecutionId)}{FormatCaller(info)}{Environment.NewLine}{info.CommandText}");
        }
#endif

        /// <inheritdoc />
        protected internal override void OnDiagnosticMessage(string message)
        {
            Trace.WriteLine(message);
        }

        //

        private static string FormatOpenMethod(ConnectionInfo info)
            => info.OpenMethod is null ? "" : $", Open Method: {GetFullMethodName(info.OpenMethod)}";

        private static string FormatException(Exception? exception)
            => exception is null ? "" : $"{exception.GetType().FullName}: {exception.Message}";

        private static string FormatBatchId(Guid? batchExecutionId)
            => batchExecutionId.HasValue ? $", Batch Id: {batchExecutionId}" : "";

        private static string FormatConnectionId(CommandExecutionInfo info)
            => info.ConnectionInfo is null ? "" : $", Connection Id: {info.ConnectionInfo.ConnectionId}";

        private static string FormatCaller(CommandExecutionInfo info)
            => info.CallerMethod is null ? "" : $", Caller: {GetFullMethodName(info.CallerMethod)}";
    }
}
