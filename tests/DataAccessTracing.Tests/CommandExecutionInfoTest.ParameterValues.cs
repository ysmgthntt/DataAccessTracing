using System.Data;
using System.Globalization;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class CommandExecutionInfoTest
    {
        [Theory]
        [InlineData(DbType.AnsiString, true)]
        [InlineData(DbType.Binary, false)]
        [InlineData(DbType.Byte, false)]
        [InlineData(DbType.Boolean, false)]
        [InlineData(DbType.Currency, false)]
        [InlineData(DbType.Date, true)]
        [InlineData(DbType.DateTime, true)]
        [InlineData(DbType.Decimal, false)]
        [InlineData(DbType.Double, false)]
        [InlineData(DbType.Guid, true)]
        [InlineData(DbType.Int16, false)]
        [InlineData(DbType.Int32, false)]
        [InlineData(DbType.Int64, false)]
        [InlineData(DbType.Object, false)]
        [InlineData(DbType.SByte, false)]
        [InlineData(DbType.Single, false)]
        [InlineData(DbType.String, true)]
        [InlineData(DbType.Time, true)]
        [InlineData(DbType.UInt16, false)]
        [InlineData(DbType.UInt32, false)]
        [InlineData(DbType.UInt64, false)]
        [InlineData(DbType.VarNumeric, false)]
        [InlineData(DbType.AnsiStringFixedLength, true)]
        [InlineData(DbType.StringFixedLength, true)]
        [InlineData(DbType.Xml, false)]
        [InlineData(DbType.DateTime2, true)]
        [InlineData(DbType.DateTimeOffset, true)]
        public void DbTypeTest(DbType dbType, bool quote)
        {
            const string sql = "SELECT @P ";
            TestParameterCollection parameters = [new TestParameter { ParameterName = "@P", Value = "value", DbType = dbType }];
            var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(DbTypeTest), s_traceHandler, false);
            string expected = $"SELECT {(quote ? "'value'" : "value")} ";
            Assert.Equal(expected, info.GetParameterExpandedCommandText());
        }

        [Theory]
        [InlineData(ParameterDirection.Input, true)]
        [InlineData(ParameterDirection.InputOutput, true)]
        [InlineData(ParameterDirection.Output, false)]
        [InlineData(ParameterDirection.ReturnValue, false)]
        public void ParameterDirectionTest(ParameterDirection direction, bool expand)
        {
            const string sql = "SELECT @P ";
            TestParameterCollection parameters = [new TestParameter { ParameterName = "@P", Value = "value", Direction = direction }];
            var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(ParameterDirectionTest), s_traceHandler, false);
            string expected = expand ? "SELECT 'value' " : sql;
            Assert.Equal(expected, info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void ParameterValueTest()
        {
            static void Test(string expected, object? value, DbType dbType = DbType.AnsiString)
            {
                const string sql = "SELECT @P ";
                TestParameterCollection parameters = [new TestParameter { ParameterName = "@P", Value = value, DbType = dbType }];
                var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(ParameterValueTest), s_traceHandler, false);
                Assert.Equal(expected, info.GetParameterExpandedCommandText());
            }
            Test("SELECT NULL ", null);
            Test("SELECT NULL ", DBNull.Value);
            Test("SELECT '1234' ", 1234);
            Test("SELECT 1234 ", 1234, DbType.Int32);
            Test("SELECT 'Saturday' ", DayOfWeek.Saturday);
            Test("SELECT 6/*Saturday*/ ", DayOfWeek.Saturday, DbType.Int32);
            Test("SELECT 6/*Saturday*/ ", DayOfWeek.Saturday, DbType.Decimal);
        }

        private enum LongEnum : long { Max = long.MaxValue, Min = long.MinValue }
        private enum UIntEnum : uint { Max = uint.MaxValue }
        private enum ULongEnum : ulong { Max = ulong.MaxValue }
        private enum SByteEnum : sbyte { Minus = -1 }

        [Fact]
        public void EnumParameterValueOutOfInt32RangeTest()
        {
            static void Test(string expected, object value)
            {
                const string sql = "SELECT @P ";
                TestParameterCollection parameters = [new TestParameter { ParameterName = "@P", Value = value, DbType = DbType.Int64 }];
                var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(EnumParameterValueOutOfInt32RangeTest), s_traceHandler, false);
                Assert.Equal(expected, info.GetParameterExpandedCommandText());
            }
            Test("SELECT 9223372036854775807/*Max*/ ", LongEnum.Max);
            Test("SELECT -9223372036854775808/*Min*/ ", LongEnum.Min);
            Test("SELECT 4294967295/*Max*/ ", UIntEnum.Max);
            Test("SELECT 18446744073709551615/*Max*/ ", ULongEnum.Max);
            Test("SELECT -1/*Minus*/ ", SByteEnum.Minus);
        }

        private static void RunWithCulture(string cultureName, Action action)
        {
            var thread = Thread.CurrentThread;
            var original = thread.CurrentCulture;
            thread.CurrentCulture = new CultureInfo(cultureName);
            try
            {
                action();
            }
            finally
            {
                thread.CurrentCulture = original;
            }
        }

        [Fact]
        public void ParameterValueIsCultureInvariantTest()
        {
            static void Test(string expected, object value, DbType dbType)
            {
                const string sql = "SELECT @P ";
                TestParameterCollection parameters = [new TestParameter { ParameterName = "@P", Value = value, DbType = dbType }];
                var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(ParameterValueIsCultureInvariantTest), s_traceHandler, false);
                Assert.Equal(expected, info.GetParameterExpandedCommandText());
            }

            foreach (var cultureName in new[] { "de-DE", "ja-JP", "en-US" })
            {
                RunWithCulture(cultureName, () =>
                {
                    Test("SELECT 1.5 ", 1.5m, DbType.Decimal);
                    Test("SELECT -1.5 ", -1.5d, DbType.Double);
                    Test("SELECT 1234567 ", 1234567, DbType.Int32);
                    Test("SELECT '2026-12-04 10:20:30' ", new DateTime(2026, 12, 4, 10, 20, 30), DbType.DateTime);
                    Test("SELECT '2026-12-04 10:20:30.123' ", new DateTime(2026, 12, 4, 10, 20, 30, 123), DbType.DateTime2);
                    Test("SELECT '2026-12-04' ", new DateTime(2026, 12, 4), DbType.Date);
                    Test("SELECT '10:20:30' ", new DateTime(2026, 12, 4, 10, 20, 30), DbType.Time);
                    Test("SELECT '2026-12-04 10:20:30 +09:00' ", new DateTimeOffset(2026, 12, 4, 10, 20, 30, TimeSpan.FromHours(9)), DbType.DateTimeOffset);
                    Test("SELECT '01:02:03' ", new TimeSpan(1, 2, 3), DbType.Time);
#if LIBRARY_NET
                    Test("SELECT '2026-12-04' ", new DateOnly(2026, 12, 4), DbType.Date);
                    Test("SELECT '10:20:30.5' ", new TimeOnly(10, 20, 30, 500), DbType.Time);
#endif
                });
            }
        }

        [Fact]
        public void QuotedParameterValueIsEscapedTest()
        {
            const string sql = "SELECT @P ";
            TestParameterCollection parameters = [new TestParameter { ParameterName = "@P", Value = "O'Reilly", DbType = DbType.String }];
            var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(QuotedParameterValueIsEscapedTest), s_traceHandler, false);
            Assert.Equal("SELECT 'O''Reilly' ", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void BinaryParameterValueTest()
        {
            var exact = new byte[32];
            for (int i = 0; i < exact.Length; i++)
                exact[i] = (byte)i;
            var tooLong = new byte[33];
            Array.Copy(exact, tooLong, exact.Length);
            tooLong[32] = 0xFF;
            const string exactHex = "0x000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F";

            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@Empty", Value = new byte[0], DbType = DbType.Binary },
                new TestParameter { ParameterName = "@Short", Value = new byte[] { 0x01, 0xAB, 0xFF }, DbType = DbType.Binary },
                new TestParameter { ParameterName = "@Exact", Value = exact, DbType = DbType.Binary },
                new TestParameter { ParameterName = "@TooLong", Value = tooLong, DbType = DbType.Binary },
                // DbType が文字列でも引用符で囲まない。
#pragma warning disable IDE0230
                new TestParameter { ParameterName = "@AsString", Value = new byte[] { 0x0A }, DbType = DbType.String },
#pragma warning restore IDE0230
            ];
            var info = CreateCommandExecutionInfo("SELECT @Empty, @Short, @Exact, @TooLong, @AsString", CommandType.Text, parameters, nameof(BinaryParameterValueTest), s_traceHandler, false);
            Assert.Equal($"SELECT 0x, 0x01ABFF, {exactHex}, {exactHex}.../*33 bytes*/, 0x0A", info.GetParameterExpandedCommandText());

            var storedProcInfo = CreateCommandExecutionInfo("TestProc", CommandType.StoredProcedure, parameters, nameof(BinaryParameterValueTest), s_traceHandler, false);
            var nl = Environment.NewLine;
            Assert.Equal("TestProc"
                + nl + "@Empty (Binary): 0x"
                + nl + "@Short (Binary): 0x01ABFF"
                + nl + $"@Exact (Binary): {exactHex}"
                + nl + $"@TooLong (Binary): {exactHex}.../*33 bytes*/"
                + nl + "@AsString (String): 0x0A"
                , storedProcInfo.GetParameterExpandedCommandText());
        }

        // 配列は PostgreSQL の配列の書き方にし、要素は要素の型から引用符で囲むかを決める。byte[] は配列ではなくバイナリとして扱う。
        // 日時や Guid の配列は、text[] にならないよう配列全体を型変換する。入れ子の配列は外側だけを型変換する。
        // 空やすべての要素が null の配列は文字列の形にし、宣言された要素の型で型変換する (要素の型が object の場合は型変換しない)。
        // UTC の日時には +00 を付ける。
        [Fact]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0300")]
        public void ArrayParameterValueTest()
        {
            var guid = new Guid("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@Ints", Value = new[] { 1, 3 }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Texts", Value = new List<string?> { "a", "it's", null }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Dates", Value = new DateTime?[] { null, new DateTime(2024, 1, 2, 3, 4, 5) }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@UtcDates", Value = new[] { new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc) }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Offsets", Value = new[] { new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(9)) }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Guids", Value = new[] { guid }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Spans", Value = new[] { new TimeSpan(1, 2, 3), new TimeSpan(1, 2, 3, 4, 500), -new TimeSpan(1, 2, 3, 4) }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Nested", Value = new[] { new[] { 1, 2 }, new[] { 3 } }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@NestedGuids", Value = new[] { new[] { guid } }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Empty", Value = new int[0], DbType = DbType.Object },
                new TestParameter { ParameterName = "@Nulls", Value = new Guid?[] { null, null }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@NestedNulls", Value = new[] { new int?[] { null }, new int?[] { null } }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@EmptyTexts", Value = new List<string>(), DbType = DbType.Object },
                new TestParameter { ParameterName = "@NullDates", Value = new DateTime?[] { null }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@EmptyObjects", Value = new object[0], DbType = DbType.Object },
                new TestParameter { ParameterName = "@Bytes", Value = new byte[] { 0x01 }, DbType = DbType.Binary },
            ];
            var info = CreateCommandExecutionInfo("SELECT @Ints, @Texts, @Dates, @UtcDates, @Offsets, @Guids, @Spans, @Nested, @NestedGuids, @Empty, @NestedNulls, @Nulls, @EmptyTexts, @NullDates, @EmptyObjects, @Bytes", CommandType.Text, parameters, nameof(ArrayParameterValueTest), s_traceHandler, false);
            Assert.Equal("SELECT ARRAY[1, 3], ARRAY['a', 'it''s', NULL], ARRAY[NULL, '2024-01-02 03:04:05']::timestamp[], "
                + "ARRAY['2024-01-02 03:04:05+00']::timestamptz[], ARRAY['2024-01-02 03:04:05 +09:00']::timestamptz[], "
                + "ARRAY['3f2504e0-4f89-11d3-9a0c-0305e82c3301']::uuid[], ARRAY['01:02:03', '1 02:03:04.5', '-1 -02:03:04']::interval[], "
                + "ARRAY[ARRAY[1, 2], ARRAY[3]], ARRAY[ARRAY['3f2504e0-4f89-11d3-9a0c-0305e82c3301']]::uuid[], "
                + "'{}'::integer[], '{{NULL}, {NULL}}'::integer[], '{NULL, NULL}'::uuid[], '{}'::text[], '{NULL}'::timestamp[], '{}', 0x01", info.GetParameterExpandedCommandText());
            var nl = Environment.NewLine;

            // 整形しても、配列の要素の区切りでは改行しない。
            var selectInfo = CreateCommandExecutionInfo("SELECT @Ints AS a, b FROM T", CommandType.Text, parameters, nameof(ArrayParameterValueTest), s_traceHandler, false);
            Assert.Equal("SELECT ARRAY[1, 3] AS a" + nl + "     , b" + nl + "  FROM T", selectInfo.GetFormattedExpandedCommandText());

            var storedProcInfo = CreateCommandExecutionInfo("TestProc", CommandType.StoredProcedure, parameters, nameof(ArrayParameterValueTest), s_traceHandler, false);
            Assert.Equal("TestProc"
                + nl + "@Ints (Object): ARRAY[1, 3]"
                + nl + "@Texts (Object): ARRAY[a, it's, NULL]"
                + nl + "@Dates (Object): ARRAY[NULL, 2024-01-02 03:04:05]"
                + nl + "@UtcDates (Object): ARRAY[2024-01-02 03:04:05+00]"
                + nl + "@Offsets (Object): ARRAY[2024-01-02 03:04:05 +09:00]"
                + nl + "@Guids (Object): ARRAY[3f2504e0-4f89-11d3-9a0c-0305e82c3301]"
                + nl + "@Spans (Object): ARRAY[01:02:03, 1 02:03:04.5, -1 -02:03:04]"
                + nl + "@Nested (Object): ARRAY[ARRAY[1, 2], ARRAY[3]]"
                + nl + "@NestedGuids (Object): ARRAY[ARRAY[3f2504e0-4f89-11d3-9a0c-0305e82c3301]]"
                + nl + "@Empty (Object): {}"
                + nl + "@Nulls (Object): {NULL, NULL}"
                + nl + "@NestedNulls (Object): {{NULL}, {NULL}}"
                + nl + "@EmptyTexts (Object): {}"
                + nl + "@NullDates (Object): {NULL}"
                + nl + "@EmptyObjects (Object): {}"
                + nl + "@Bytes (Binary): 0x01"
                , storedProcInfo.GetParameterExpandedCommandText());
        }

        [Fact]
        public void GuidParameterValueTest()
        {
            var guid = new Guid("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@Guid", Value = guid, DbType = DbType.Guid },
                // DbType が Guid 以外でも値が Guid なら引用符で囲む。
                new TestParameter { ParameterName = "@Object", Value = guid, DbType = DbType.Object },
                // 値が文字列でも DbType が Guid なら引用符で囲む。
                new TestParameter { ParameterName = "@Text", Value = "3f2504e0-4f89-11d3-9a0c-0305e82c3301", DbType = DbType.Guid },
            ];
            var info = CreateCommandExecutionInfo("SELECT @Guid, @Object, @Text", CommandType.Text, parameters, nameof(GuidParameterValueTest), s_traceHandler, false);
            Assert.Equal("SELECT '3f2504e0-4f89-11d3-9a0c-0305e82c3301', '3f2504e0-4f89-11d3-9a0c-0305e82c3301', '3f2504e0-4f89-11d3-9a0c-0305e82c3301'", info.GetParameterExpandedCommandText());

            var storedProcInfo = CreateCommandExecutionInfo("TestProc", CommandType.StoredProcedure, parameters, nameof(GuidParameterValueTest), s_traceHandler, false);
            var nl = Environment.NewLine;
            Assert.Equal("TestProc"
                + nl + "@Guid (Guid): 3f2504e0-4f89-11d3-9a0c-0305e82c3301"
                + nl + "@Object (Object): 3f2504e0-4f89-11d3-9a0c-0305e82c3301"
                + nl + "@Text (Guid): 3f2504e0-4f89-11d3-9a0c-0305e82c3301"
                , storedProcInfo.GetParameterExpandedCommandText());
        }

        [Fact]
        public void StoredProcParameterValueIsCultureInvariantTest()
        {
            RunWithCulture("de-DE", () =>
            {
                TestParameterCollection parameters =
                [
                    new TestParameter { ParameterName = "@Amount", Value = 1.5m, DbType = DbType.Decimal },
                    new TestParameter { ParameterName = "@At", Value = new DateTime(2026, 12, 4, 10, 20, 30), DbType = DbType.DateTime },
                    new TestParameter { ParameterName = "@Name", Value = "O'Reilly", DbType = DbType.String },
                    new TestParameter { ParameterName = "@Empty", Value = "", DbType = DbType.String },
                    new TestParameter { ParameterName = "@Null", Value = DBNull.Value, DbType = DbType.String },
                    new TestParameter { ParameterName = "@Day", Value = DayOfWeek.Saturday, DbType = DbType.Int32 },
                    new TestParameter { ParameterName = "@DayName", Value = DayOfWeek.Saturday, DbType = DbType.String },
                ];
                var info = CreateCommandExecutionInfo("TestProc", CommandType.StoredProcedure, parameters, nameof(StoredProcParameterValueIsCultureInvariantTest), s_traceHandler, false);
                var nl = Environment.NewLine;
                Assert.Equal("TestProc"
                    + nl + "@Amount (Decimal): 1.5"
                    + nl + "@At (DateTime): 2026-12-04 10:20:30"
                    + nl + "@Name (String): O'Reilly"
                    + nl + "@Empty (String): "
                    + nl + "@Null (String): NULL"
                    + nl + "@Day (Int32): 6/*Saturday*/"
                    + nl + "@DayName (String): Saturday"
                    , info.GetParameterExpandedCommandText());
            });
        }

        [Fact]
        public void GetStoredProcCommandTextTest()
        {
            const string sql = "TestProc";
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@Param1", Value = "VALUE1", DbType = DbType.AnsiString, Direction = ParameterDirection.Input },
                new TestParameter { ParameterName = "@Param2", Value = "VALUE2", DbType = DbType.Decimal, Direction = ParameterDirection.Output },
                new TestParameter { ParameterName = "@Param3", Value = "VALUE3", DbType = DbType.Object, Direction = ParameterDirection.InputOutput },
                new TestParameter { ParameterName = "@Param4", Value = "VALUE4", DbType = DbType.Boolean, Direction = ParameterDirection.ReturnValue },
            ];
            var info = CreateCommandExecutionInfo(sql, CommandType.StoredProcedure, parameters, nameof(GetStoredProcCommandTextTest), s_traceHandler, false);
            var extendedCommandText = info.GetParameterExpandedCommandText();
            var nl = Environment.NewLine;
            Assert.Equal("TestProc"
                + nl + "@Param1 (AnsiString): VALUE1"
                + nl + "@Param2 (Decimal Output): VALUE2"
                + nl + "@Param3 (Object InputOutput): VALUE3"
                + nl + "@Param4 (Boolean ReturnValue): VALUE4"
                , extendedCommandText);
        }
    }
}
