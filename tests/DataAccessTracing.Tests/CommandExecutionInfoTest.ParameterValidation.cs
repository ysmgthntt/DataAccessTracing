using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class CommandExecutionInfoTest
    {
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
        public void InvalidParameterExceptionMessageContainsMissingParameterNames()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@a", Value = "secret-a", DbType = DbType.String },
                new TestParameter { ParameterName = "@b", Value = "secret-b", DbType = DbType.String },
            ];
            var info = CreateCommandExecutionInfo("SELECT 'command-text'", CommandType.Text, parameters,
                nameof(InvalidParameterExceptionMessageContainsMissingParameterNames), new DefaultDataAccessTraceHandler(), true);

            var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
            Assert.Equal($"Parameters are not referenced in the command text: @a, @b (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void InvalidParameterExceptionMessageContainsDuplicateParameterNamesOnce()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@a", Value = 1, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@a", Value = 2, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@b", Value = 3, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@b", Value = 4, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT @a, @b", CommandType.Text, parameters,
                nameof(InvalidParameterExceptionMessageContainsDuplicateParameterNamesOnce), new DefaultDataAccessTraceHandler(), true);

            var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
            Assert.Equal(InvalidParameterReason.DuplicateParameterName, ex.Reason);
            Assert.Equal(4, ex.InvalidParameters.Length);
            Assert.Equal($"Duplicate parameter names were detected: @a, @b (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void InvalidParameterExceptionThrowsWhenDetailsIsNull()
        {
            Assert.Throws<ArgumentNullException>("details", () => new InvalidParameterException(null!));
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
                    // 名前のないパラメーターは、メッセージでは (unnamed) と表示する。
                    Assert.Equal($"Parameters are not referenced in the command text: (unnamed) (CommandText hash: {info.CommandTextHash})", ex.Message);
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

        // パラメーターが多い場合 (9 個以上) は、重複の検出方法が総当たりから HashSet に切り替わる。
        [Fact]
        public void ParameterValidationDetectsDuplicateAmongManyParameters()
        {
            string[] names = ["@a", "@b", "@c", "@d", "@e", "@f", "@g", "@h", "@i"];
            var parameters = new TestParameterCollection();
            foreach (string name in names)
                parameters.Add(new TestParameter { ParameterName = name, Value = 1, DbType = DbType.Int32 });
            string sql = "SELECT " + string.Join(", ", names) + ", @A";

            CreateInfo(ParameterBindingMode.Named).Begin();

            parameters.Add(new TestParameter { ParameterName = "@A", Value = 2, DbType = DbType.Int32 });
            CreateInfo(ParameterBindingMode.NamedCaseSensitive).Begin();

            var ex = Assert.Throws<InvalidParameterException>(() => CreateInfo(ParameterBindingMode.Named).Begin());
            Assert.Equal(InvalidParameterReason.DuplicateParameterName, ex.Reason);
            Assert.Equal(new[] { "@a", "@A" }, ex.InvalidParameters.Select(p => p.ParameterName).ToArray());

            CommandExecutionInfo CreateInfo(ParameterBindingMode bindingMode)
                => CreateCommandExecutionInfo(sql, CommandType.Text, parameters,
                    nameof(ParameterValidationDetectsDuplicateAmongManyParameters), new DefaultDataAccessTraceHandler(), true, bindingMode);
        }
    }
}
