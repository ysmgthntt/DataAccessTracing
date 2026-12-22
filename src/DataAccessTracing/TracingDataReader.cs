//#define NPGSQL_ERROR_TEST

using System.Collections;
using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;
using System.Reflection;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    internal sealed class TracingDataReader : DbDataReader
#if !NETFRAMEWORK
        // 実装しない場合、GetColumnSchema 拡張メソッドは GetSchemaTable からの互換処理になり、
        // プロバイダー固有の DbColumn や NumericPrecision などの情報が失われるため、内部の DataReader に委譲する。
        , IDbColumnSchemaGenerator
#endif
    {
        private readonly DbDataReader _innerReader;
        private readonly DataAccessTraceHandler _traceHandler;
        private readonly DataReaderInfo _info;
        // dispose check
        private readonly CommandBehavior _behavior;
        private readonly TracingConnection? _connection;

        internal TracingDataReader(DbDataReader innerReader, TracingContext context, MethodBase? creationMethod, Guid executionId, Guid? batchExecutionId, CommandBehavior behavior, TracingConnection? connection)
        {
            _innerReader = innerReader;
            _traceHandler = context.TraceHandler;
            _info = new DataReaderInfo(creationMethod, executionId, batchExecutionId, context.StopwatchFactory());
            // dispose check
            _behavior = behavior;
            _connection = connection;
        }

        private int _rowCount;

        //

        public override object this[int ordinal] => _innerReader[ordinal];

        public override object this[string name] => _innerReader[name];

        public override int Depth => _innerReader.Depth;

        public override int FieldCount => _innerReader.FieldCount;

        public override bool HasRows => _innerReader.HasRows;

        public override bool IsClosed => _innerReader.IsClosed;

        public override int RecordsAffected => _innerReader.RecordsAffected;

        public override int VisibleFieldCount => _innerReader.VisibleFieldCount;

        public override void Close()
        {
            _innerReader.Close();
            CloseDataReader();
        }

        public override bool GetBoolean(int ordinal) => _innerReader.GetBoolean(ordinal);

        public override byte GetByte(int ordinal) => _innerReader.GetByte(ordinal);

        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => _innerReader.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);

        public override char GetChar(int ordinal) => _innerReader.GetChar(ordinal);

        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => _innerReader.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);

        public override string GetDataTypeName(int ordinal) => _innerReader.GetDataTypeName(ordinal);

        public override DateTime GetDateTime(int ordinal) => _innerReader.GetDateTime(ordinal);

        public override decimal GetDecimal(int ordinal) => _innerReader.GetDecimal(ordinal);

        public override double GetDouble(int ordinal) => _innerReader.GetDouble(ordinal);

        public override IEnumerator GetEnumerator()
            // Read を呼ばせるためにここで DbEnumerator を作成する。
            => new DbEnumerator(this, IsCommandBehavior(CommandBehavior.CloseConnection));

        public override Type GetFieldType(int ordinal) => _innerReader.GetFieldType(ordinal);

        public override float GetFloat(int ordinal) => _innerReader.GetFloat(ordinal);

        public override Guid GetGuid(int ordinal) => _innerReader.GetGuid(ordinal);

        public override short GetInt16(int ordinal) => _innerReader.GetInt16(ordinal);

        public override int GetInt32(int ordinal) => _innerReader.GetInt32(ordinal);

        public override long GetInt64(int ordinal) => _innerReader.GetInt64(ordinal);

        public override string GetName(int ordinal) => _innerReader.GetName(ordinal);

        public override int GetOrdinal(string name) => _innerReader.GetOrdinal(name);

        public override DataTable? GetSchemaTable()
        {
            // from DbDataAdapter
            _info.Used();
            return _innerReader.GetSchemaTable();
        }

        public override string GetString(int ordinal) => _innerReader.GetString(ordinal);

        public override object GetValue(int ordinal) => _innerReader.GetValue(ordinal);

        public override int GetValues(object[] values) => _innerReader.GetValues(values);

        public override bool IsDBNull(int ordinal) => _innerReader.IsDBNull(ordinal);

        public override bool NextResult()
        {
            // from DbDataAdapter
            _info.Used();
            return _innerReader.NextResult();
        }

        public override bool Read()
        {
            _info.Used();
            if (_innerReader.Read())
            {
                _rowCount++;
                return true;
            }
            return false;
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2215")]
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _innerReader.Dispose();

            // Npgsql 対応。
            // DbDataReader.Dispose(true) は Close を呼び出す。
            // this.Close は _innerReader.Close を呼び出す。
            // _innerReader.Dispose → _innerReader.Close の順に呼び出されると、 Npgsql の動作がおかしくなる。
            // _innerReader.Dispose で Close 処理はされているため、 base.Dispose は呼び出さないようにする。
#if NPGSQL_ERROR_TEST
            base.Dispose(disposing);
#endif

            if (disposing)
            {
                // base.Dispose を呼ばないことで Close が呼ばれないので、ここで CloseDataReader を呼ぶ。
#if !NPGSQL_ERROR_TEST
                CloseDataReader();
#endif
                // finalizer で例外を発生させるとプロセスが終了するため、 unused は disposing の時のみ通知するようにする。
                // DbDataReader は Component ではないため、現状ランタイムから disposing == false で呼ばれることはない。
                CompleteDispose();
            }
        }

        // Dispose / DisposeAsync の最後に、ファイナライザーを抑止し、未使用なら通知する。
        private void CompleteDispose()
        {
            // dispose check
            GC.SuppressFinalize(this);
            SuppressConnectionFinalizer(_connection, _behavior);
            if (!_info.IsUsed)
                _traceHandler.OnUnusedObjectDetected(_info);
        }

        //

        // GetDbDataReader は GetData から呼ばれるため、 GetData を呼ぶ。
        protected override DbDataReader GetDbDataReader(int ordinal) => _innerReader.GetData(ordinal);

        public override Type GetProviderSpecificFieldType(int ordinal) => _innerReader.GetProviderSpecificFieldType(ordinal);

        public override object GetProviderSpecificValue(int ordinal) => _innerReader.GetProviderSpecificValue(ordinal);

        public override int GetProviderSpecificValues(object[] values) => _innerReader.GetProviderSpecificValues(values);

#if !NET35
        public override T GetFieldValue<T>(int ordinal) => _innerReader.GetFieldValue<T>(ordinal);

        public override Task<T> GetFieldValueAsync<T>(int ordinal, CancellationToken cancellationToken) => _innerReader.GetFieldValueAsync<T>(ordinal, cancellationToken);

        public override Stream GetStream(int ordinal) => _innerReader.GetStream(ordinal);

        public override TextReader GetTextReader(int ordinal) => _innerReader.GetTextReader(ordinal);

        public override Task<bool> IsDBNullAsync(int ordinal, CancellationToken cancellationToken) => _innerReader.IsDBNullAsync(ordinal, cancellationToken);

        public override Task<bool> NextResultAsync(CancellationToken cancellationToken)
        {
            _info.Used();
            return _innerReader.NextResultAsync(cancellationToken);
        }

        public override Task<bool> ReadAsync(CancellationToken cancellationToken)
        {
            _info.Used();
            // 内部のリーダーが Task を返す前に投げた例外は、失敗した Task に変換せず、 NextResultAsync と同じくそのまま呼び出し元に伝える。
            Task<bool> readTask = _innerReader.ReadAsync(cancellationToken);
            // バッファ内の行は同期的に完了することが多いため、その場合はステートマシンを経由せずに返す。
            if (readTask.Status != TaskStatus.RanToCompletion)
                return AwaitReadAsync(readTask);

            if (readTask.Result)
                _rowCount++;
            return readTask;

            // 同期完了時にクロージャを割り当てないよう、readTask はキャプチャせずに引数で受け取る。
            async Task<bool> AwaitReadAsync(Task<bool> pendingTask)
            {
                if (await pendingTask.ConfigureAwait(false))
                {
                    _rowCount++;
                    return true;
                }
                return false;
            }
        }

#if !NETFRAMEWORK
        public override async Task CloseAsync()
        {
            await _innerReader.CloseAsync().ConfigureAwait(false);
            CloseDataReader();
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2215")]
        public override async ValueTask DisposeAsync()
        {
            await _innerReader.DisposeAsync().ConfigureAwait(false);
            // Npgsql 対応。
            // base.Dispose を呼ぶと同期版の Close が呼ばれるので、ここでは呼ばない。
#if NPGSQL_ERROR_TEST
            base.Dispose(true);
#else
            // base.Dispose を呼ばないことで Close が呼ばれないので、ここで CloseDataReader を呼ぶ。
            CloseDataReader();
#endif
            CompleteDispose();
        }
#endif
#endif

#if !NETFRAMEWORK
        public ReadOnlyCollection<DbColumn> GetColumnSchema()
        {
            _info.Used();
            return _innerReader.GetColumnSchema();
        }
#endif

#if NET
        public override Task<ReadOnlyCollection<DbColumn>> GetColumnSchemaAsync(CancellationToken cancellationToken = default)
        {
            _info.Used();
            return _innerReader.GetColumnSchemaAsync(cancellationToken);
        }

        public override Task<DataTable?> GetSchemaTableAsync(CancellationToken cancellationToken = default)
        {
            _info.Used();
            return _innerReader.GetSchemaTableAsync(cancellationToken);
        }
#endif

        private bool _closed;

        private void CloseDataReader()
        {
            if (_closed)
                return;
            _info.Close(_rowCount);
            _traceHandler.OnDataReaderClosed(_info);
            _closed = true;
        }

        private bool IsCommandBehavior(CommandBehavior condition)
            => (condition == (condition & _behavior));

        internal static void SuppressConnectionFinalizer(TracingConnection? connection, CommandBehavior behavior)
        {
            if (connection is not null && (behavior & CommandBehavior.CloseConnection) != 0)
                GC.SuppressFinalize(connection);
        }

        // dispose check
        ~TracingDataReader() => DataAccessTraceHandler.NotifyDisposeLeak(_traceHandler, _info);
    }
}
