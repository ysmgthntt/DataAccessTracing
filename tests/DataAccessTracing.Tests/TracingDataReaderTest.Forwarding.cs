using System.Data;
using System.Data.Common;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingDataReaderTest
    {
        // 転送の確認用に、既定の実装と区別できる値を返す DataReader。確認しないメンバーは使用しない。
        private sealed class ForwardingTestDataReader : DbDataReader
        {
            public MemoryStream Stream { get; } = new();
            public StringReader TextReader { get; } = new("text");

            public override int Depth => 2;
            public override bool HasRows => true;
            public override int RecordsAffected => 3;
            public override int VisibleFieldCount => 4;
            public override Type GetProviderSpecificFieldType(int ordinal) => typeof(Guid);
            public override object GetProviderSpecificValue(int ordinal) => "specific";
            public override int GetProviderSpecificValues(object[] values) => 5;
#if !NET35
            public CancellationToken IsDBNullCancellationToken { get; private set; }

            public override Stream GetStream(int ordinal) => Stream;
            public override TextReader GetTextReader(int ordinal) => TextReader;
            public override Task<bool> IsDBNullAsync(int ordinal, CancellationToken cancellationToken)
            {
                IsDBNullCancellationToken = cancellationToken;
                return Task.FromResult(true);
            }
#endif

            public override object this[int ordinal] => throw new NotSupportedException();
            public override object this[string name] => throw new NotSupportedException();
            public override int FieldCount => throw new NotSupportedException();
            public override bool IsClosed => false;
            public override void Close() { }
            public override DataTable GetSchemaTable() => throw new NotSupportedException();
            public override bool GetBoolean(int ordinal) => throw new NotSupportedException();
            public override byte GetByte(int ordinal) => throw new NotSupportedException();
            public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();
            public override char GetChar(int ordinal) => throw new NotSupportedException();
            public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();
            public override string GetDataTypeName(int ordinal) => throw new NotSupportedException();
            public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();
            public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();
            public override double GetDouble(int ordinal) => throw new NotSupportedException();
            public override System.Collections.IEnumerator GetEnumerator() => throw new NotSupportedException();
            public override Type GetFieldType(int ordinal) => throw new NotSupportedException();
            public override float GetFloat(int ordinal) => throw new NotSupportedException();
            public override Guid GetGuid(int ordinal) => throw new NotSupportedException();
            public override short GetInt16(int ordinal) => throw new NotSupportedException();
            public override int GetInt32(int ordinal) => throw new NotSupportedException();
            public override long GetInt64(int ordinal) => throw new NotSupportedException();
            public override string GetName(int ordinal) => throw new NotSupportedException();
            public override int GetOrdinal(string name) => throw new NotSupportedException();
            public override string GetString(int ordinal) => throw new NotSupportedException();
            public override object GetValue(int ordinal) => throw new NotSupportedException();
            public override int GetValues(object[] values) => throw new NotSupportedException();
            public override bool IsDBNull(int ordinal) => throw new NotSupportedException();
            public override bool NextResult() => throw new NotSupportedException();
            public override bool Read() => throw new NotSupportedException();
        }

        private static TracingDataReader CreateForwardingTracingDataReader(ForwardingTestDataReader inner)
        {
            var traceHandler = new TestTraceHandler { DataReaderClosed = (_) => { } };
            return new TracingDataReader(inner, new TracingContext(traceHandler), null, Guid.NewGuid(), null, CommandBehavior.Default, null);
        }

        [Fact]
        public void PropertiesAndOperationsAreForwarded()
        {
            using var inner = new ForwardingTestDataReader();
            using var reader = CreateForwardingTracingDataReader(inner);

            Assert.Equal(2, reader.Depth);
            Assert.True(reader.HasRows);
            Assert.Equal(3, reader.RecordsAffected);
            Assert.Equal(4, reader.VisibleFieldCount);
            Assert.Equal(typeof(Guid), reader.GetProviderSpecificFieldType(0));
            Assert.Equal("specific", reader.GetProviderSpecificValue(0));
            Assert.Equal(5, reader.GetProviderSpecificValues(new object[1]));
#if !NET35
            Assert.Same(inner.Stream, reader.GetStream(0));
            Assert.Same(inner.TextReader, reader.GetTextReader(0));
#endif
        }

        [Fact]
#if !NET35
        public async Task AsyncOperationsAreForwarded()
        {
            using var inner = new ForwardingTestDataReader();
            using var reader = CreateForwardingTracingDataReader(inner);

            Assert.True(await reader.IsDBNullAsync(0, TestContext.Current.CancellationToken));
            Assert.Equal(TestContext.Current.CancellationToken, inner.IsDBNullCancellationToken);
        }
#else
        public void AsyncOperationsAreForwarded() { }
#endif
    }
}
