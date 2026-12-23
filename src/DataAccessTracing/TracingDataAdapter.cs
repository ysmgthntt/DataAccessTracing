using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Internal;

namespace DataAccessTracing
{
    internal sealed partial class TracingDataAdapter : DbDataAdapter, IDbDataAdapter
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

        private RowUpdateEventProxy<RowUpdatingEventArgs> InnerRowUpdating => field ??= new(_innerAdapter, nameof(RowUpdating));
        private RowUpdateEventProxy<RowUpdatedEventArgs> InnerRowUpdated => field ??= new(_innerAdapter, nameof(RowUpdated));

        // 内部のアダプターに RowUpdating / RowUpdated のイベントがあるか。 Snowflake や ClickHouse、 MiniProfiler のアダプターなどにはない。
        private bool HasInnerRowEvents => InnerRowUpdating.IsAvailable && InnerRowUpdated.IsAvailable;

        // プロバイダーが Update を override していても (Oracle など)、ラッパーを通さない場合と同じ動作になるよう、内部のアダプターで実行する。
        // ただし、イベントがないと行ごとの実行が分からないため、基底の実装でラッパーのコマンドを実行し、通知はコマンドに任せる。
        // この場合は override が呼ばれないが、イベントがないのに Update を override しているプロバイダーは、更新できない AdomdClient しか見当たらない。
        // バッチ更新は、ラッパーがバッチ用のメソッド (InitializeBatching など) を実装していないため、常に内部のアダプターで実行する。
        private bool UpdatesWithInnerAdapter => UpdateBatchSize != 1 || HasInnerRowEvents;

        public override int Update(DataSet dataSet)
        {
            // 変更された行がない場合、基底の実装は下の Update を呼ばないため、ここで使用済みにする。
            // 変更された行がある場合は下の Update でも呼ばれるが、使用済みの印を付けるだけのため、 2 回呼んでも問題ない。
            MarkAsUsedForUpdate();
            // 基底の実装は、下の Update を呼んでコマンドを実行する。 IsExecutingUpdate はそこで設定されるため、ここでは設定しない。
            return UpdatesWithInnerAdapter
                ? UpdateWithTrace(() => _innerAdapter.Update(dataSet))
                : base.Update(dataSet);
        }

        // 変更された行があれば、どのオーバーロードも、基底の実装からこのメソッドが呼ばれる (Update(DataSet) は、上で内部のアダプターを使わない場合だけ)。
        protected override int Update(DataRow[] dataRows, DataTableMapping tableMapping)
        {
            MarkAsUsedForUpdate();
            if (UpdatesWithInnerAdapter)
                return UpdateWithTrace(() => UpdateInnerAdapter(_innerAdapter, dataRows, tableMapping));

#if REPEATED_QUERY_DETECTION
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

        // DataRowState.Added の行しかない場合など、実行しないコマンドがあっても、設定済みのコマンドはすべて使用済みにする。
        private void MarkAsUsedForUpdate()
        {
            _info.Used();
            (SelectCommand as TracingCommand)?.Used();
            (InsertCommand as TracingCommand)?.Used();
            (UpdateCommand as TracingCommand)?.Used();
            (DeleteCommand as TracingCommand)?.Used();
        }

        // 内部のアダプターの Update(DataRow[], DataTableMapping) を呼ぶ手段。 protected のため、直接は呼べない。
#if NET
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(Update))]
        private static extern int UpdateInnerAdapter(DbDataAdapter adapter, DataRow[] dataRows, DataTableMapping tableMapping);
#else
        private static Func<DbDataAdapter, DataRow[], DataTableMapping, int>? s_innerUpdateRows;

        private static int UpdateInnerAdapter(DbDataAdapter adapter, DataRow[] dataRows, DataTableMapping tableMapping)
        {
            if (s_innerUpdateRows is null)
            {
                MethodInfo method = typeof(DbDataAdapter).GetMethod(nameof(Update), BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(DataRow[]), typeof(DataTableMapping)], null)!;
                s_innerUpdateRows = (Func<DbDataAdapter, DataRow[], DataTableMapping, int>)Delegate.CreateDelegate(typeof(Func<DbDataAdapter, DataRow[], DataTableMapping, int>), method);
            }
            return s_innerUpdateRows(adapter, dataRows, tableMapping);
        }
#endif

        // RowUpdateTracer がスタックトレースからこのメソッドのフレームを探すため、インライン化されないようにする。
        [MethodImpl(MethodImplOptions.NoInlining)]
        private int UpdateWithTrace(Func<int> innerAdapterMethod)
        {
            // 行のイベントなどから入れ子で Update した場合のため、終了時は元の値に戻す。
            bool wasUpdatingInnerAdapter = _isUpdatingInnerAdapter;
            RowUpdateTracer? outerTracer = _currentTracer;
            _isUpdatingInnerAdapter = true;
            try
            {
                CopyToInnerAdapterForUpdate();

                // バッチ実行では、 RowUpdating は行ごとに発生するがバッチに追加するだけで、実行と RowUpdated はバッチごとに 1 回になる。
                // 行ごとに開始と終了を対応付ける通知が成り立たず、終了のない開始の通知だけが出てしまうため、トレースの対象外とする。
                bool isTraced = _innerAdapter.UpdateBatchSize == 1;
                // The tracer holds per-Update state, including the stack trace and the pending execution.
                // Reusing an earlier tracer would reference the previous Update's state.
                using var tracer = isTraced ? new RowUpdateTracer(this, InnerRowUpdating, InnerRowUpdated) : null;
                _currentTracer = tracer;
                return innerAdapterMethod();
            }
            finally
            {
                _currentTracer = outerTracer;
                _isUpdatingInnerAdapter = wasUpdatingInnerAdapter;
            }
        }

        // 1 回の Update で、行ごとの RowUpdating から RowUpdated までを 1 回のコマンドの実行として通知する。
        // 作成時に内部のアダプターのイベントを購読し、 Dispose で購読を解除する。
        private sealed class RowUpdateTracer : IDisposable
        {
            private readonly TracingDataAdapter _adapter;
            private StackTrace? _stackTrace;
            // _stackTrace の中の、 UpdateWithTrace のフレームの位置。
            private int _updateFrameIndex;
            // _callerContext の設定で特定した呼び出し元。
            private MethodBase? _caller;
            private TracingContext? _callerContext;
            private readonly RowUpdateEventProxy<RowUpdatingEventArgs> _updating;
            private readonly RowUpdateEventProxy<RowUpdatedEventArgs> _updated;
            private readonly Action<RowUpdatingEventArgs>? _outerUpdating;
            private readonly Action<RowUpdatedEventArgs>? _outerUpdated;
            private readonly Dictionary<IDbCommand, CommandInfo> _commandInfos = [];
            private CommandExecutionInfo? _pending;
            private DataRow? _pendingRow;

            public RowUpdateTracer(TracingDataAdapter adapter,
                RowUpdateEventProxy<RowUpdatingEventArgs> updating, RowUpdateEventProxy<RowUpdatedEventArgs> updated)
            {
                _adapter = adapter;
                _updating = updating;
                _updated = updated;

                _outerUpdating = updating.AddEventHandler(OnRowUpdating);
                try
                {
                    _outerUpdated = updated.AddEventHandler(OnRowUpdated);
                }
                catch
                {
                    // コンストラクターで例外が発生すると Dispose が呼ばれないため、先に購読した RowUpdating をここで解除する。
                    updating.RemoveEventHandler(_outerUpdating);
                    throw;
                }
            }

            public void Dispose()
            {
                DisposePending();
                _updated.RemoveEventHandler(_outerUpdated);
                _updating.RemoveEventHandler(_outerUpdating);
            }

            // 入れ子のバッチ更新はコールバックを登録しないため、その行のイベントも外側のトレーサーに届く。トレースの対象外のため無視する。
            private bool IsCurrent => _adapter._currentTracer == this;

            private void OnRowUpdating(RowUpdatingEventArgs e)
            {
                // 通常はどの行も同じ設定のため、直前の結果を使う。
                MethodBase? GetCallerMethod(TracingContext context)
                {
                    if (_callerContext != context)
                    {
                        _caller = context.IsCallerMethodCaptureEnabled ? FindCallerMethod(context) : null;
                        _callerContext = context;
                    }
                    return _caller;
                }

                // スタックトレースは、取得が有効な設定のコマンドを最初に実行する行で、 1 回だけ取得する。
                // 実行するコマンドは RowUpdating まで決まらない (差し替えや CommandBuilder による生成がある) ため、取得が必要かは開始時には分からない。
                // ここで取得すると、内部のアダプターの OnRowUpdating (Npgsql など System. 以外の名前空間) などのフレームも含まれるため、
                // それらを呼び出し元としないよう、 UpdateWithTrace より外側のフレームだけを調べる。
                MethodBase? FindCallerMethod(TracingContext context)
                {
                    static bool IsUpdateFrame(StackFrame? frame)
                        => frame?.GetMethod() is { Name: nameof(UpdateWithTrace) } method && method.DeclaringType == typeof(TracingDataAdapter);

                    if (_stackTrace is null)
                    {
                        _stackTrace = new StackTrace();
                        while (_updateFrameIndex < _stackTrace.FrameCount && !IsUpdateFrame(_stackTrace.GetFrame(_updateFrameIndex)))
                            _updateFrameIndex++;
                    }
                    return CallerMethodResolver.FindCallerMethod(_stackTrace, _updateFrameIndex, context);
                }

                // ラッパーがあるコマンドはコマンドの設定で、ないコマンドはアダプターの設定で通知する。
                CommandExecutionInfo CreateExecutionInfo(DbCommand command, TracingCommand? replacement)
                {
                    DbCommand? statementCommand = e.StatementType switch
                    {
                        StatementType.Insert => _adapter.InsertCommand,
                        StatementType.Update => _adapter.UpdateCommand,
                        StatementType.Delete => _adapter.DeleteCommand,
                        _ => null,
                    };
                    var tracingCommand = replacement ?? statementCommand as TracingCommand;
                    if (tracingCommand is not null && tracingCommand.Wraps(command))
                        return tracingCommand.CreateExecutionInfo(nameof(Update), GetCallerMethod(tracingCommand.Context), isQuery: false);

                    // ここに来るのは、ラッパーのないコマンド（内部の CommandBuilder が作ったものなど）である。
                    // RowUpdating のハンドラーがアダプターのコマンドを差し替えた場合も、実行するコマンドと一致しなくなり、ここに来る。
                    // RowUpdating は internal な型のイベントで利用者は購読できないため、差し替える前のラッパーは保持しない (DataTable のイベントでの差し替えは一致する)。
                    // CommandBuilder が作ったコマンドは SelectCommand の接続とトランザクションを引き継いでいるため、 SelectCommand から情報を取得する。
                    var context = _adapter._context;
                    MethodBase? callerMethod = GetCallerMethod(context);
                    if (!_commandInfos.TryGetValue(command, out var commandInfo))
                    {
                        commandInfo = new CommandInfo(callerMethod);
                        _commandInfos.Add(command, commandInfo);
                    }
                    var selectCommand = _adapter.SelectCommand as TracingCommand;
                    var connectionInfo = selectCommand?.Connection is TracingConnection connection && connection.InnerConnection == command.Connection
                        ? connection.Info : null;
                    // 完了したトランザクションを除くため、 Transaction ではなく ActiveTransaction を使う。
                    var transactionInfo = selectCommand?.ActiveTransaction is TracingTransaction transaction && transaction.InnerTransaction == command.Transaction
                        ? transaction.Info : null;
                    return new CommandExecutionInfo(commandInfo, connectionInfo, transactionInfo, command.CommandText, command.CommandType,
                        command.Parameters, nameof(Update), callerMethod, context, context.StopwatchFactory());
                }

                if (!IsCurrent)
                    return;
                DisposePending();
                _adapter.CopyRowSettingsToInnerAdapter();
                if (e.Status != UpdateStatus.Continue || e.Command is not DbCommand command)
                    return;

                // ハンドラーがラッパーに差し替えた場合は、プロバイダーが自身のコマンドを受け取れるよう、内部のコマンドに戻す。
                // ラッパーのまま実行すると、ラッパーからも通知され、 1 回の実行を二重に通知することになる。
                // ここに来るのは、ラッパーの設定を受け付けるプロバイダー (Npgsql など) だけである。 SqlClient などでは、設定した時点で e.Command が null になる。
                var replacement = command as TracingCommand;
                if (replacement is not null)
                    e.Command = command = replacement.GetInnerCommand();

                var info = CreateExecutionInfo(command, replacement);
                try
                {
                    info.TraceHandler.NotifyCommandExecuting(info);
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
                if (!IsCurrent)
                    return;
                _adapter.CopyRowSettingsToInnerAdapter();
                if (_pending is null || !ReferenceEquals(_pendingRow, e.Row))
                    return;
                var info = _pending;
                _pending = null;
                _pendingRow = null;
                try
                {
                    if (e.Errors is not null)
                    {
                        info.TraceHandler.NotifyCommandException(info, e.Errors);
                    }
                    else
                    {
                        info.RecordsAffected = e.RecordsAffected;
                        info.TraceHandler.NotifyCommandExecuted(info);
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
                    info.TraceHandler.NotifyCommandException(info, ex);
                    throw;
                }
                info.TraceHandler.NotifyCommandExecuted(info);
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
            CopyRowSettingsToInnerAdapter();
            _innerAdapter.AcceptChangesDuringFill = AcceptChangesDuringFill;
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

        // Update で行ごとに読まれる設定を渡す。コマンドと違って設定されたことが分からないため、 Update の途中では行ごとのイベントでも渡す。
        // バッチ更新では行ごとのイベントを購読しないため、途中の変更は反映されない。
        private void CopyRowSettingsToInnerAdapter()
        {
            _innerAdapter.AcceptChangesDuringUpdate = AcceptChangesDuringUpdate;
            _innerAdapter.ContinueUpdateOnError = ContinueUpdateOnError;
        }

        // Update を内部のアダプターで実行する前に、設定とコマンドを渡す。
        private void CopyToInnerAdapterForUpdate()
        {
            CopySettingsToInnerAdapter();
            // Command builders use the select command's schema to generate update commands.
            _innerAdapter.SelectCommand = GetInnerCommand(SelectCommand);
            _innerAdapter.InsertCommand = GetInnerCommand(InsertCommand);
            _innerAdapter.UpdateCommand = GetInnerCommand(UpdateCommand);
            _innerAdapter.DeleteCommand = GetInnerCommand(DeleteCommand);
        }

        // 内部のアダプターで Update を実行中か。
        private bool _isUpdatingInnerAdapter;
        // 実行中の Update (入れ子の場合は最も内側のもの) のトレーサー。トレースしないバッチ更新では null。
        private RowUpdateTracer? _currentTracer;

        // DbDataAdapter の SelectCommand などは、 IDbDataAdapter を通して読み書きされる。
        // Update は行ごとにコマンドを読むため、途中 (DataTable のイベントなど) で差し替えられた場合も次の行で使われるよう、内部のアダプターにも渡す。
        // Update の間だけ渡すのは、設定しただけのコマンドを使用済みにしないため。
        IDbCommand? IDbDataAdapter.SelectCommand
        {
            get;
            set
            {
                field = value;
                if (_isUpdatingInnerAdapter)
                    _innerAdapter.SelectCommand = GetInnerCommand(value);
            }
        }

        IDbCommand? IDbDataAdapter.InsertCommand
        {
            get;
            set
            {
                field = value;
                if (_isUpdatingInnerAdapter)
                    _innerAdapter.InsertCommand = GetInnerCommand(value);
            }
        }

        IDbCommand? IDbDataAdapter.UpdateCommand
        {
            get;
            set
            {
                field = value;
                if (_isUpdatingInnerAdapter)
                    _innerAdapter.UpdateCommand = GetInnerCommand(value);
            }
        }

        IDbCommand? IDbDataAdapter.DeleteCommand
        {
            get;
            set
            {
                field = value;
                if (_isUpdatingInnerAdapter)
                    _innerAdapter.DeleteCommand = GetInnerCommand(value);
            }
        }

        private static DbCommand? GetInnerCommand(IDbCommand? command)
            => command is TracingCommand tracingCommand ? tracingCommand.GetInnerCommand() : (DbCommand?)command;

        private void InnerAdapter_FillError(object? sender, FillErrorEventArgs e) => OnFillError(e);

        // unused check
        // innerAdapter を呼び出したもの以外は base の DbDataAdapter に直接処理されるため、 override して Used を実施しておく。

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

        // dispose check
        ~TracingDataAdapter() => DataAccessTraceHandler.NotifyDisposeLeak(_traceHandler, _info);
    }
}
