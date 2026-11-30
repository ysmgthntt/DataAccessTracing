using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class CommandExecutionInfoTest
    {
        private static readonly DataAccessTraceHandler s_traceHandler = new EmptyTraceHandler();
        private sealed class EmptyTraceHandler : DataAccessTraceHandler { }

        private static CommandExecutionInfo CreateCommandExecutionInfo(string commandText, CommandType commandType, TestParameterCollection parameters,
            string executionMethodName, DataAccessTraceHandler traceHandler, bool isParameterValidationEnabled, ParameterBindingMode bindingMode = ParameterBindingMode.Named)
            => new(new CommandInfo(), null, null, commandText, commandType, parameters, executionMethodName, null,
                new TracingContext(traceHandler, isParameterValidationEnabled, bindingMode), SystemStopwatch.Factory());

        [Fact]
        public void GetParameterExpandedCommandText()
        {
            const string sql = "SELECT @P, @PPP, @PP, @日本, @日本語, @日本語コード, @C1, @C1, @C1000, @C10, @C100";
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@PP", Value = "VALUE1", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@P", Value = "VALUE2", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@PPP", Value = "VALUE3", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@日本語", Value = "VALUE4", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@日本語コード", Value = "VALUE5", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@日本", Value = "VALUE6", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@C1", Value = "VALUE7", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@C100", Value = "VALUE8", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@C10", Value = "VALUE9", DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(GetParameterExpandedCommandText), s_traceHandler, false);
            var extendedCommandText = info.GetParameterExpandedCommandText();
            Assert.Equal("SELECT VALUE2, VALUE3, VALUE1, VALUE6, VALUE4, VALUE5, VALUE7, VALUE7, VALUE80, VALUE9, VALUE8", extendedCommandText);
        }

        [Fact]
        public void ExpandedValuesAreNotReplaced()
        {
            foreach (bool validationEnabled in new[] { false, true })
            {
                TestParameterCollection parameters =
                [
                    new TestParameter { ParameterName = "@long", Value = "@p @long", DbType = DbType.String },
                    new TestParameter { ParameterName = "@p", Value = "@long", DbType = DbType.String },
                ];
                var info = CreateCommandExecutionInfo("SELECT @long, @p, @long", CommandType.Text, parameters,
                    nameof(ExpandedValuesAreNotReplaced), new DefaultDataAccessTraceHandler(), validationEnabled);

                Assert.Equal("SELECT '@p @long', '@long', '@p @long'", info.GetParameterExpandedCommandText());
                info.Begin();
            }
        }

        [Fact]
        public void ParameterValidationIgnoresExpandedValues()
        {
            foreach (bool expandBeforeValidation in new[] { false, true })
            {
                TestParameterCollection parameters =
                [
                    new TestParameter { ParameterName = "@long", Value = "@p", DbType = DbType.String },
                    new TestParameter { ParameterName = "@p", Value = "other", DbType = DbType.String },
                ];
                var info = CreateCommandExecutionInfo("SELECT @long", CommandType.Text, parameters,
                    nameof(ParameterValidationIgnoresExpandedValues), new DefaultDataAccessTraceHandler(), true);

                if (expandBeforeValidation)
                    Assert.Equal("SELECT '@p'", info.GetParameterExpandedCommandText());

                var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
                Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
                var invalidParameter = Assert.Single(ex.InvalidParameters);
                Assert.Equal("@p", invalidParameter.ParameterName);
                Assert.Equal("SELECT '@p'", info.GetParameterExpandedCommandText());
            }
        }

        [Fact]
        public void ParameterValidationMatchesOutputNamesWithoutExpandingThem()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@long", Value = "unused", Direction = ParameterDirection.Output },
                new TestParameter { ParameterName = "@p", Value = "value", DbType = DbType.String, Direction = ParameterDirection.InputOutput },
            ];
            var info = CreateCommandExecutionInfo("SELECT @long, @p", CommandType.Text, parameters,
                nameof(ParameterValidationMatchesOutputNamesWithoutExpandingThem), new DefaultDataAccessTraceHandler(), true);
            info.Begin();
            Assert.Equal("SELECT @long, 'value'", info.GetParameterExpandedCommandText());

            var missing = CreateCommandExecutionInfo("SELECT @p", CommandType.Text, parameters,
                nameof(ParameterValidationMatchesOutputNamesWithoutExpandingThem), new DefaultDataAccessTraceHandler(), true);
            var ex = Assert.Throws<InvalidParameterException>(() => missing.Begin());
            Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
            var invalidParameter = Assert.Single(ex.InvalidParameters);
            Assert.Equal("@long", invalidParameter.ParameterName);
        }

        [Fact]
        public void LongerOutputNameTakesPrecedenceOverShorterInputName()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@P", Value = 1, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@PPP", Direction = ParameterDirection.Output },
            ];
            var info = CreateCommandExecutionInfo("SELECT @PPP, @P", CommandType.Text, parameters,
                nameof(LongerOutputNameTakesPrecedenceOverShorterInputName), new DefaultDataAccessTraceHandler(), true);
            info.Begin();
            Assert.Equal("SELECT @PPP, 1", info.GetParameterExpandedCommandText());

            var missing = CreateCommandExecutionInfo("SELECT @PPP", CommandType.Text, parameters,
                nameof(LongerOutputNameTakesPrecedenceOverShorterInputName), new DefaultDataAccessTraceHandler(), true);
            var ex = Assert.Throws<InvalidParameterException>(() => missing.Begin());
            Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
            var invalidParameter = Assert.Single(ex.InvalidParameters);
            Assert.Equal("@P", invalidParameter.ParameterName);
        }

        [Fact]
        public void EmptyParameterNameDoesNotPreventExpansion()
        {
            foreach (bool validationEnabled in new[] { false, true })
            {
                foreach (string? name in new string?[] { null, "" })
                {
                    TestParameterCollection parameters =
                    [
                        new TestParameter { ParameterName = name, Value = 1 },
                        new TestParameter { ParameterName = "@P", Value = 42, DbType = DbType.Int32 },
                    ];
                    var info = CreateCommandExecutionInfo("SELECT ?, @P", CommandType.Text, parameters,
                        nameof(EmptyParameterNameDoesNotPreventExpansion), s_traceHandler, validationEnabled);
                    Assert.Equal("SELECT ?, 42", info.GetParameterExpandedCommandText());
                    Assert.Equal("SELECT ?, 42", info.GetParameterExpandedCommandText());
                }
            }
        }

        [Fact]
        public void EmptyParameterNameIsReportedDuringValidation()
        {
            foreach (bool expandFirst in new[] { false, true })
            {
                foreach (string? name in new string?[] { null, "" })
                {
                    TestParameterCollection parameters =
                    [
                        new TestParameter { ParameterName = name, Value = 1 },
                        new TestParameter { ParameterName = "@P", Value = 42, DbType = DbType.Int32 },
                    ];
                    var info = CreateCommandExecutionInfo("SELECT ?, @P", CommandType.Text, parameters,
                        nameof(EmptyParameterNameIsReportedDuringValidation), new DefaultDataAccessTraceHandler(), true);

                    if (expandFirst)
                        Assert.Equal("SELECT ?, 42", info.GetParameterExpandedCommandText());

                    var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
                    Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
                    Assert.Same(info, ex.ExecutionInfo);
                    var invalidParameter = Assert.Single(ex.InvalidParameters);
                    Assert.Equal(name, invalidParameter.ParameterName);
                    Assert.Equal("SELECT ?, 42", info.GetParameterExpandedCommandText());
                }
            }
        }

        [Fact]
        public void EmptyParameterNameNotifiesCustomValidationHandler()
        {
            TestParameterCollection parameters = [new TestParameter { ParameterName = "", Value = 1 }];
            var notifications = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler { InvalidParameterDetected = details => notifications.Add(details) };
            var info = CreateCommandExecutionInfo("", CommandType.Text, parameters,
                nameof(EmptyParameterNameNotifiesCustomValidationHandler), handler, true);

            info.Begin();

            Assert.Equal("", info.GetParameterExpandedCommandText());
            var notification = Assert.Single(notifications);
            Assert.Equal(InvalidParameterReason.MissingInCommandText, notification.Reason);
            Assert.Same(info, notification.ExecutionInfo);
            var invalidParameter = Assert.Single(notification.InvalidParameters);
            Assert.Equal("", invalidParameter.ParameterName);
        }

        [Fact]
        public void PositionalExpansionUsesParameterOrder()
        {
            foreach (bool validationEnabled in new[] { false, true })
            {
                TestParameterCollection parameters =
                [
                    new TestParameter { ParameterName = "same", Value = "? @p", DbType = DbType.String },
                    new TestParameter { ParameterName = "same", Value = 42, DbType = DbType.Int32, Direction = ParameterDirection.InputOutput },
                    new TestParameter { ParameterName = "", Direction = ParameterDirection.Output },
                    new TestParameter { ParameterName = "", Direction = ParameterDirection.ReturnValue },
                    new TestParameter { ParameterName = "@p", Value = DBNull.Value },
                ];
                var info = CreateCommandExecutionInfo("SELECT ?, ?, ?, ?, ?, ?", CommandType.Text, parameters,
                    nameof(PositionalExpansionUsesParameterOrder), new DefaultDataAccessTraceHandler(), validationEnabled, ParameterBindingMode.PositionalQuestionMark);
                Assert.Equal("SELECT '? @p', 42, ?, ?, NULL, ?", info.GetParameterExpandedCommandText());
                info.Begin();
                Assert.Equal("SELECT '? @p', 42, ?, ?, NULL, ?", info.GetParameterExpandedCommandText());
            }
        }

#if NETFRAMEWORK
        [Fact]
        public void PositionalExpansionSupportsOdbcAndOleDbParameters()
        {
            foreach (System.Data.Common.DbProviderFactory factory in new System.Data.Common.DbProviderFactory[]
            {
                System.Data.Odbc.OdbcFactory.Instance,
                System.Data.OleDb.OleDbFactory.Instance,
            })
            {
                using var command = factory.CreateCommand()!;
                command.CommandType = CommandType.Text;
                command.CommandText = "SELECT ?, ?";
                var first = command.CreateParameter();
                first.ParameterName = "second";
                first.DbType = DbType.Int32;
                first.Value = 10;
                command.Parameters.Add(first);
                var second = command.CreateParameter();
                second.ParameterName = "first";
                second.DbType = DbType.Int32;
                second.Value = 20;
                command.Parameters.Add(second);
                var context = new TracingContext(new DefaultDataAccessTraceHandler(), true, ParameterBindingMode.PositionalQuestionMark);
                var info = new CommandExecutionInfo(new CommandInfo(), null, null, command.CommandText, command.CommandType, command.Parameters,
                    nameof(PositionalExpansionSupportsOdbcAndOleDbParameters), null, context, SystemStopwatch.Factory());
                info.Begin();
                Assert.Equal("SELECT 10, 20", info.GetParameterExpandedCommandText());
            }
        }
#endif

        [Fact]
        public void PositionalValidationReportsOnlyUnmatchedParameters()
        {
            foreach (bool expandFirst in new[] { false, true })
            {
                TestParameterCollection parameters =
                [
                    new TestParameter { ParameterName = "same", Value = 1, DbType = DbType.Int32 },
                    new TestParameter { ParameterName = "same", Value = 2, DbType = DbType.Int32 },
                    new TestParameter { ParameterName = "", Value = 3, DbType = DbType.Int32 },
                ];
                var info = CreateCommandExecutionInfo("SELECT ?", CommandType.Text, parameters,
                    nameof(PositionalValidationReportsOnlyUnmatchedParameters), new DefaultDataAccessTraceHandler(), true, ParameterBindingMode.PositionalQuestionMark);
                if (expandFirst)
                    Assert.Equal("SELECT 1", info.GetParameterExpandedCommandText());
                var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
                Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
                Assert.Equal(2, ex.InvalidParameters.Length);
                Assert.Equal(2, ex.InvalidParameters[0].Value);
                Assert.Equal(3, ex.InvalidParameters[1].Value);
            }
        }

        [Fact]
        public void PositionalExpansionDoesNotParseSql()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "", Value = 1, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "", Value = 2, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT '?', ? -- ?", CommandType.Text, parameters,
                nameof(PositionalExpansionDoesNotParseSql), s_traceHandler, false, ParameterBindingMode.PositionalQuestionMark);
            Assert.Equal("SELECT '1', 2 -- ?", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void PositionalModePreservesStoredProcedureBehavior()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "same", Value = 1, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "same", Value = 2, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("Proc?", CommandType.StoredProcedure, parameters,
                nameof(PositionalModePreservesStoredProcedureBehavior), new DefaultDataAccessTraceHandler(), true, ParameterBindingMode.PositionalQuestionMark);
            string expected = "Proc?" + Environment.NewLine + "same (Int32): 1" + Environment.NewLine + "same (Int32): 2";
            Assert.Equal(expected, info.GetParameterExpandedCommandText());
            var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
            Assert.Equal(InvalidParameterReason.DuplicateParameterName, ex.Reason);
            Assert.Equal(2, ex.InvalidParameters.Length);
        }

        [Fact]
        public void PositionalModeKeepsUnmatchedPlaceholders()
        {
            foreach (bool validationEnabled in new[] { false, true })
            {
                TestParameterCollection parameters = [];
                var info = CreateCommandExecutionInfo("SELECT ?, ?", CommandType.Text, parameters,
                    nameof(PositionalModeKeepsUnmatchedPlaceholders), new DefaultDataAccessTraceHandler(), validationEnabled, ParameterBindingMode.PositionalQuestionMark);
                info.Begin();
                Assert.Equal("SELECT ?, ?", info.GetParameterExpandedCommandText());
            }
        }

        [Fact]
        public void ParameterValidationMissingInCommandText()
        {
            var defaultTraceHandler = new DefaultDataAccessTraceHandler();
            const string sql = "SELECT @P, @PPP, @P, @PPP";
            TestParameterCollection validParams =
            [
                new TestParameter { ParameterName = "@P", Value = "VALUE1" },
                new TestParameter { ParameterName = "@PPP", Value = "VALUE3" },
            ];
            CreateCommandExecutionInfo(sql, CommandType.Text, validParams, nameof(ParameterValidationMissingInCommandText), defaultTraceHandler, true)
                .Begin();

            TestParameterCollection invalidParams =
            [
                new TestParameter { ParameterName = "@P", Value = "VALUE1" },
                new TestParameter { ParameterName = "@PP", Value = "VALUE2" },
                new TestParameter { ParameterName = "@PPP", Value = "VALUE3" },
                new TestParameter { ParameterName = "@PPPP", Value = "VALUE4" },
            ];
            {
                int invalidCount = 0;
                CommandExecutionInfo? invalidInfo = null;
                var traceHandler = new TestTraceHandler
                {
                    InvalidParameterDetected = (info) =>
                    {
                        Assert.Equal(InvalidParameterReason.MissingInCommandText, info.Reason);
                        Assert.Equal(invalidInfo, info.ExecutionInfo);
                        Assert.Equal(sql, info.ExecutionInfo.CommandText);
                        Assert.Equal(2, info.InvalidParameters.Length);
                        Assert.Single(info.InvalidParameters, p => p.ParameterName == "@PP");
                        Assert.Single(info.InvalidParameters, p => p.ParameterName == "@PPPP");
                        invalidCount++;
                    },
                };
                invalidInfo = CreateCommandExecutionInfo(sql, CommandType.Text, invalidParams, nameof(ParameterValidationMissingInCommandText), traceHandler, true);
                Assert.Equal(0, invalidCount);
                invalidInfo.Begin();
                Assert.Equal(1, invalidCount);

                invalidInfo = CreateCommandExecutionInfo(sql, CommandType.Text, invalidParams, nameof(ParameterValidationMissingInCommandText), defaultTraceHandler, true);
                var ex = Assert.Throws<InvalidParameterException>(() => invalidInfo.Begin());
                Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
                Assert.Equal(invalidInfo, ex.ExecutionInfo);
                Assert.Equal(sql, ex.ExecutionInfo.CommandText);
                Assert.Equal(2, ex.InvalidParameters.Length);
                Assert.Single(ex.InvalidParameters, p => p.ParameterName == "@PP");
                Assert.Single(ex.InvalidParameters, p => p.ParameterName == "@PPPP");
                Assert.Equal(1, invalidCount);
            }

            const string storedProc = "TestProc";
            CreateCommandExecutionInfo(storedProc, CommandType.StoredProcedure, invalidParams, nameof(ParameterValidationMissingInCommandText), defaultTraceHandler, true)
                .Begin();
        }

        [Fact]
        public void ParameterValidationDuplicateParameterName()
        {
            var defaultTraceHandler = new DefaultDataAccessTraceHandler();
            string sql = "SELECT @P, @PP, @PPP";
            TestParameterCollection validParams =
            [
                new TestParameter { ParameterName = "@P", Value = "VALUE1" },
                new TestParameter { ParameterName = "@PP", Value = "VALUE2" },
                new TestParameter { ParameterName = "@PPP", Value = "VALUE3" },
            ];
            CreateCommandExecutionInfo(sql, CommandType.Text, validParams, nameof(ParameterValidationDuplicateParameterName), defaultTraceHandler, true)
                .Begin();

            TestParameterCollection invalidParams =
            [
                new TestParameter { ParameterName = "@P", Value = "VALUE1" },
                new TestParameter { ParameterName = "@PP", Value = "VALUE2" },
                new TestParameter { ParameterName = "@PPP", Value = "VALUE3" },
                new TestParameter { ParameterName = "@P", Value = "VALUE4" },
                new TestParameter { ParameterName = "@PPP", Value = "VALUE5" },
                new TestParameter { ParameterName = "@P", Value = "VALUE6" },
            ];

            int invalidCount = 0;
            CommandExecutionInfo? invalidInfo = null;
            var traceHandler = new TestTraceHandler
            {
                InvalidParameterDetected = (info) =>
                {
                    Assert.Equal(InvalidParameterReason.DuplicateParameterName, info.Reason);
                    Assert.Equal(invalidInfo, info.ExecutionInfo);
                    Assert.Equal(sql, info.ExecutionInfo.CommandText);
                    Assert.Equal(5, info.InvalidParameters.Length);
                    Assert.Equal(3, info.InvalidParameters.Count(p => p.ParameterName == "@P"));
                    Assert.Equal(2, info.InvalidParameters.Count(p => p.ParameterName == "@PPP"));
                    invalidCount++;
                },
            };
            {
                invalidInfo = CreateCommandExecutionInfo(sql, CommandType.Text, invalidParams, nameof(ParameterValidationDuplicateParameterName), traceHandler, true);
                Assert.Equal(0, invalidCount);
                invalidInfo.Begin();
                Assert.Equal(1, invalidCount);

                invalidInfo = CreateCommandExecutionInfo(sql, CommandType.Text, invalidParams, nameof(ParameterValidationDuplicateParameterName), defaultTraceHandler, true);
                var ex = Assert.Throws<InvalidParameterException>(() => invalidInfo.Begin());
                Assert.Equal(InvalidParameterReason.DuplicateParameterName, ex.Reason);
                Assert.Equal(invalidInfo, ex.ExecutionInfo);
                Assert.Equal(sql, ex.ExecutionInfo.CommandText);
                Assert.Equal(5, ex.InvalidParameters.Length);
                Assert.Equal(3, ex.InvalidParameters.Count(p => p.ParameterName == "@P"));
                Assert.Equal(2, ex.InvalidParameters.Count(p => p.ParameterName == "@PPP"));
                Assert.Equal(1, invalidCount);
            }
            {
                sql = "TestProc";
                invalidInfo = CreateCommandExecutionInfo(sql, CommandType.StoredProcedure, invalidParams, nameof(ParameterValidationDuplicateParameterName), traceHandler, true);
                Assert.Equal(1, invalidCount);
                invalidInfo.Begin();
                Assert.Equal(2, invalidCount);

                invalidInfo = CreateCommandExecutionInfo(sql, CommandType.StoredProcedure, invalidParams, nameof(ParameterValidationDuplicateParameterName), defaultTraceHandler, true);
                var ex = Assert.Throws<InvalidParameterException>(() => invalidInfo.Begin());
                Assert.Equal(InvalidParameterReason.DuplicateParameterName, ex.Reason);
                Assert.Equal(invalidInfo, ex.ExecutionInfo);
                Assert.Equal(sql, ex.ExecutionInfo.CommandText);
                Assert.Equal(5, ex.InvalidParameters.Length);
                Assert.Equal(3, ex.InvalidParameters.Count(p => p.ParameterName == "@P"));
                Assert.Equal(2, ex.InvalidParameters.Count(p => p.ParameterName == "@PPP"));
                Assert.Equal(2, invalidCount);
            }
        }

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
        [InlineData(DbType.Guid, false)]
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
