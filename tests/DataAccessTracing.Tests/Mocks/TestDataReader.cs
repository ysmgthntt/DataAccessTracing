using System.Collections;
using System.Data;
using System.Data.Common;

namespace DataAccessTracing.Tests.Mocks
{
    internal sealed class TestDataReader(DbDataReader dataReader, TestConnection? connection, CommandBehavior commandBehavior) : DbDataReader
    {
        public override object this[int ordinal] => dataReader[ordinal];

        public override object this[string name] => dataReader[name];

        public override int Depth => dataReader.Depth;

        public override int FieldCount => dataReader.FieldCount;

        public override bool HasRows => dataReader.HasRows;

        public override bool IsClosed => dataReader.IsClosed;

        public override int RecordsAffected => dataReader.RecordsAffected;

        public override bool GetBoolean(int ordinal) => dataReader.GetBoolean(ordinal);
        public override byte GetByte(int ordinal) => dataReader.GetByte(ordinal);
        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => dataReader.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);
        public override char GetChar(int ordinal) => dataReader.GetChar(ordinal);
        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => dataReader.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);
        public override string GetDataTypeName(int ordinal) => dataReader.GetDataTypeName(ordinal);
        public override DateTime GetDateTime(int ordinal) => dataReader.GetDateTime(ordinal);
        public override decimal GetDecimal(int ordinal) => dataReader.GetDecimal(ordinal);
        public override double GetDouble(int ordinal) => dataReader.GetDouble(ordinal);
        public override IEnumerator GetEnumerator() => dataReader.GetEnumerator();
        //[return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties)]
        public override Type GetFieldType(int ordinal) => dataReader.GetFieldType(ordinal);
        public override float GetFloat(int ordinal) => dataReader.GetFloat(ordinal);
        public override Guid GetGuid(int ordinal) => dataReader.GetGuid(ordinal);
        public override short GetInt16(int ordinal) => dataReader.GetInt16(ordinal);
        public override int GetInt32(int ordinal) => dataReader.GetInt32(ordinal);
        public override long GetInt64(int ordinal) => dataReader.GetInt64(ordinal);
        public override string GetName(int ordinal) => dataReader.GetName(ordinal);
        public override int GetOrdinal(string name) => dataReader.GetOrdinal(name);
        public override string GetString(int ordinal) => dataReader.GetString(ordinal);
        public override object GetValue(int ordinal) => dataReader.GetValue(ordinal);
        public override int GetValues(object[] values) => dataReader.GetValues(values);
        public override bool IsDBNull(int ordinal) => dataReader.IsDBNull(ordinal);
        public override bool NextResult() => dataReader.NextResult();
        public override bool Read() => dataReader.Read();

        public override DataTable? GetSchemaTable() => dataReader.GetSchemaTable();
        public override void Close()
        {
            dataReader?.Close();
            if ((commandBehavior & CommandBehavior.CloseConnection) != 0)
                connection?.Close();
        }

        //

        public bool IsDisposed { get; set; }

        // GetData で返す入れ子の DataReader。null の場合は既定の動作 (NotSupportedException) となる。
        public Func<int, DbDataReader>? NestedReaderFactory { get; set; }

        protected override DbDataReader GetDbDataReader(int ordinal)
            => NestedReaderFactory is null ? base.GetDbDataReader(ordinal) : NestedReaderFactory(ordinal);

#if !NET35
        // ReadAsync で返す Task。null の場合は既定の動作 (Read を呼び出し、完了済みの Task を返す) となる。
        public Func<Task<bool>>? ReadAsyncFactory { get; set; }

        public override Task<bool> ReadAsync(CancellationToken cancellationToken)
            => ReadAsyncFactory is null ? base.ReadAsync(cancellationToken) : ReadAsyncFactory();
#endif

        // Dispose 時に throw する例外。破棄の失敗を確認するテストで使用する。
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
}
