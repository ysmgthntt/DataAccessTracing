using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class BindingModePositionalTest
    {
        private static readonly DataAccessTraceHandler s_traceHandler = new EmptyTraceHandler();
        private sealed class EmptyTraceHandler : DataAccessTraceHandler { }

        private static CommandExecutionInfo CreateCommandExecutionInfo(string commandText, CommandType commandType, TestParameterCollection parameters,
            string executionMethodName, DataAccessTraceHandler traceHandler, bool isParameterValidationEnabled, ParameterBindingMode bindingMode)
        {
            var context = new TracingContext(traceHandler, bindingMode, isParameterValidationEnabled: isParameterValidationEnabled);
            return new(new CommandInfo(context), null, null, commandText, commandType, parameters, executionMethodName, null, context, SystemStopwatch.Factory());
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
                    nameof(PositionalExpansionUsesParameterOrder), new DefaultDataAccessTraceHandler(), validationEnabled, ParameterBindingMode.Positional);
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
                var context = new TracingContext(new DefaultDataAccessTraceHandler(), ParameterBindingMode.Positional, isParameterValidationEnabled: true);
                var info = new CommandExecutionInfo(new CommandInfo(context), null, null, command.CommandText, command.CommandType, command.Parameters,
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
                    nameof(PositionalValidationReportsOnlyUnmatchedParameters), new DefaultDataAccessTraceHandler(), true, ParameterBindingMode.Positional);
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
                nameof(PositionalExpansionDoesNotParseSql), s_traceHandler, false, ParameterBindingMode.Positional);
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
                nameof(PositionalModePreservesStoredProcedureBehavior), new DefaultDataAccessTraceHandler(), true, ParameterBindingMode.Positional);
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
                    nameof(PositionalModeKeepsUnmatchedPlaceholders), new DefaultDataAccessTraceHandler(), validationEnabled, ParameterBindingMode.Positional);
                info.Begin();
                Assert.Equal("SELECT ?, ?", info.GetParameterExpandedCommandText());
            }
        }
    }
}
