using System.Data;
using System.Data.Common;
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
