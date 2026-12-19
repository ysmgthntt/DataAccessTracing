using System.Collections;
using System.Data;
using System.Globalization;
using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Formatting;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class RepeatedQueryTest
    {
        [Fact]
        public void CounterDoesNotAddShapesBeyondCapacity()
        {
            // 上限は 10,000 件で、すぐに埋まるため定数のまま確認する。
            var counter = new RepeatedQueryCounter();
            int count;
            for (int i = 0; i < RepeatedQueryCounter.Capacity; i++)
            {
                // 上限ちょうどまで数えることを確かめるため、最後の形まで回数を確認する。
                Assert.False(counter.Increment($"SELECT {i} FROM T", 2, () => "", out count, out _));
                Assert.Equal(1, count);
            }

            // 上限に達した後の新しい形は数えない。
            Assert.False(counter.Increment("SELECT A FROM T", 2, () => "", out count, out _));
            Assert.Equal(0, count);
            Assert.False(counter.Increment("SELECT A FROM T", 2, () => "", out count, out _));
            Assert.Equal(0, count);

            // 数えている形は引き続き数えて通知する。
            Assert.True(counter.Increment("SELECT 0 FROM T", 2, () => "", out count, out _));
            Assert.Equal(2, count);
        }

        // ---- 値の組み合わせの数 ----

        [Fact]
        public void DistinctParameterSetCountEqualsExecutionCountWhenAllValuesDiffer()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 1);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 2);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 3);
            var details = Assert.Single(detected);
            Assert.Equal(3, details.ExecutionCount);
            Assert.Equal(3, details.DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountIsOneForSameValues()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 1);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 1);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 1);
            var details = Assert.Single(detected);
            Assert.Equal(3, details.ExecutionCount);
            Assert.Equal(1, details.DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountIsOneWithoutValues()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T");
            ExecuteScalar(connection, "SELECT A FROM T");
            Assert.Equal(1, Assert.Single(detected).DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountCountsMixedValues()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 4);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 1);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 1);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 2);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE Id = @p0", 2);
            var details = Assert.Single(detected);
            Assert.Equal(4, details.ExecutionCount);
            Assert.Equal(2, details.DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountCountsLiterals()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = 1");
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = 2");
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id = 1");
            Assert.Equal(2, Assert.Single(detected).DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountDistinguishesInListLengths()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            // 要素数の違う IN リストは同じ形に畳まれるが、値の組み合わせは別に数える。
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id IN (1, 2)");
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id IN (1, 2, 3)");
            ExecuteScalar(connection, "SELECT A FROM T WHERE Id IN (1, 2)");
            var details = Assert.Single(detected);
            Assert.Equal(3, details.ExecutionCount);
            Assert.Equal(2, details.DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountSeparatesValues()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            // 値をつなげると同じ文字列になる組み合わせも区別する。
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = @p0 AND Y = @p1", 1, 23);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = @p0 AND Y = @p1", 12, 3);
            Assert.Equal(2, Assert.Single(detected).DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountSeparatesLiteralsAndParameters()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = 1 AND Y = @p0", 23);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = 12 AND Y = @p0", 3);
            Assert.Equal(2, Assert.Single(detected).DistinctParameterSetCount);

            // IN リストはリテラルとパラメーターのどちらも同じ形に畳むため、リテラルとパラメーターの境目が違っても区別する。
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = 1 AND Y IN (2, @p0)", 3);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = 1 AND Y IN (@p0, @p1)", 2, 3);
            Assert.Equal(2, detected.Count);
            Assert.Equal(2, detected[1].DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountIgnoresOutputParameters()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            for (int i = 0; i < 2; i++)
            {
                ExecuteScalar(connection, "SELECT @o = A FROM T WHERE Id = @p0", command =>
                {
                    AddParameter(command, "@p0", 1);
                    AddParameter(command, "@o", i, direction: ParameterDirection.Output);
                    AddParameter(command, "@r", i, direction: ParameterDirection.ReturnValue);
                });
            }
            Assert.Equal(1, Assert.Single(detected).DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountCountsInputOutputParameters()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            for (int i = 0; i < 2; i++)
                ExecuteScalar(connection, "SELECT @p0 = A FROM T WHERE Id = @p0", command => AddParameter(command, "@p0", i, direction: ParameterDirection.InputOutput));
            Assert.Equal(2, Assert.Single(detected).DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountUsesRawValueOfSensitiveParameter()
        {
            var detected = new List<RepeatedQueryDetails>();
            var masking = new SensitiveParameterMasking(SensitiveParameterMasking.DefaultKeywords, true);
            var context = new TracingContext(CreateTraceHandler(detected.Add), sensitiveParameterMasking: masking, repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            // マスキングは表示のためのもので、数えるときは元の値を使う。
            ExecuteScalar(connection, "SELECT A FROM T WHERE Password = @Password", command => AddParameter(command, "@Password", "a"));
            ExecuteScalar(connection, "SELECT A FROM T WHERE Password = @Password", command => AddParameter(command, "@Password", "b"));
            Assert.Equal(2, Assert.Single(detected).DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountCountsStoredProcedureParameters()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "GetItem", command => AddParameter(command, "@Id", 1), CommandType.StoredProcedure);
            ExecuteScalar(connection, "GetItem", command => AddParameter(command, "@Id", 2), CommandType.StoredProcedure);
            ExecuteScalar(connection, "GetItem", command => AddParameter(command, "@Id", 2), CommandType.StoredProcedure);
            var details = Assert.Single(detected);
            Assert.Equal(3, details.ExecutionCount);
            Assert.Equal(2, details.DistinctParameterSetCount);
        }

        [Fact]
        public void CounterReleasesValueKeysAfterNotification()
        {
            var counter = new RepeatedQueryCounter();
            int valueKeyCount = 0;
            string GetValueKey() => (++valueKeyCount).ToString(CultureInfo.InvariantCulture);

            Assert.False(counter.Increment("SELECT A FROM T", 2, GetValueKey, out _, out int distinctParameterSetCount));
            Assert.Equal(0, distinctParameterSetCount);
            Assert.True(counter.Increment("SELECT A FROM T", 2, GetValueKey, out _, out distinctParameterSetCount));
            Assert.Equal(2, distinctParameterSetCount);

            var entries = counter.GetPrivateFieldValue<IDictionary>("_entries");
            Assert.NotNull(entries);
            object? entry = entries!["SELECT A FROM T"];
            Assert.NotNull(entry);
            Assert.Null(entry.GetType().GetProperty("ValueKeys", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(entry, null));

            // 通知後は数えるだけで、値のキーを作らない。
            Assert.False(counter.Increment("SELECT A FROM T", 2, GetValueKey, out int count, out distinctParameterSetCount));
            Assert.Equal(3, count);
            Assert.Equal(0, distinctParameterSetCount);
            Assert.Equal(2, valueKeyCount);
        }

        [Fact]
        public void ScopeReleasesValueKeysWhenDisposed()
        {
            var context = new TracingContext(CreateTraceHandler((_) => Assert.Fail()), repeatedQueryThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);
            var scope = DataAccessTrace.BeginScope();
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = @p0", 1);
            ExecuteScalarWithValues(connection, "SELECT A FROM T WHERE X = @p0", 2);
            scope.Dispose();

            // 通知前の値 (マスキング前のパラメーターの値を含む) は消し、回数は残す。
            var counter = scope.GetPrivateFieldValue<RepeatedQueryCounter>("_repeatedQueryCounter");
            var entries = counter!.GetPrivateFieldValue<IDictionary>("_entries");
            object entry = entries!["SELECT A FROM T WHERE X = @p0"]!;
            var valueKeys = (ICollection<string>?)entry.GetType().GetProperty("ValueKeys", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(entry, null);
            Assert.NotNull(valueKeys);
            Assert.Empty(valueKeys);
            Assert.Equal(2, entry.GetType().GetProperty("Count", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(entry, null));
        }

        [Fact]
        public void CounterDoesNotCreateValueKeyBeyondCapacity()
        {
            var counter = new RepeatedQueryCounter();
            for (int i = 0; i < RepeatedQueryCounter.Capacity; i++)
                counter.Increment($"SELECT {i} FROM T", 2, () => "", out _, out _);

            int valueKeyCount = 0;
            Assert.False(counter.Increment("SELECT A FROM T", 2, () => (++valueKeyCount).ToString(CultureInfo.InvariantCulture), out int count, out int distinctParameterSetCount));
            Assert.Equal(0, count);
            Assert.Equal(0, distinctParameterSetCount);
            Assert.Equal(0, valueKeyCount);
        }

        [Fact]
        public void CounterNotifiesOnceWhenValueKeyReentersCounter()
        {
            var counter = new RepeatedQueryCounter();
            int notificationCount = 0;

            // 値のキーを作る間に、同じ形を数えた場合 (書式化で利用者のコードが同じスコープのクエリを実行した場合など)。
            bool outerNotified = counter.Increment("SELECT A FROM T", 1, () =>
            {
                if (counter.Increment("SELECT A FROM T", 1, () => "inner", out int innerCount, out int innerDistinctParameterSetCount))
                {
                    notificationCount++;
                    Assert.True(innerDistinctParameterSetCount <= innerCount);
                }
                return "outer";
            }, out int count, out int distinctParameterSetCount);
            if (outerNotified)
            {
                notificationCount++;
                Assert.True(distinctParameterSetCount <= count);
            }

            Assert.Equal(1, notificationCount);
        }

        [Fact]
        public void CounterDoesNotAddShapeWhenCapacityIsReachedWhileCreatingValueKey()
        {
            var counter = new RepeatedQueryCounter();
            for (int i = 0; i < RepeatedQueryCounter.Capacity - 1; i++)
                counter.Increment($"SELECT {i} FROM T", 2, () => "", out _, out _);

            // 値のキーを作る間に、別の形が最後の空きを使った場合は、改めて確認して数えない。
            Assert.False(counter.Increment("SELECT A FROM T", 1, () =>
            {
                counter.Increment("SELECT B FROM T", 2, () => "", out _, out _);
                return "";
            }, out int count, out int distinctParameterSetCount));
            Assert.Equal(0, count);
            Assert.Equal(0, distinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountCountsValueThatFailsToFormatAsOneCombination()
        {
            // マスキングされるパラメーター (展開では書式化しない) と、されないパラメーターの両方を確かめる。
            foreach (var name in new[] { "@Password", "@p0" })
            {
                var detected = new List<RepeatedQueryDetails>();
                var masking = new SensitiveParameterMasking(SensitiveParameterMasking.DefaultKeywords, true);
                var context = new TracingContext(CreateTraceHandler(detected.Add), sensitiveParameterMasking: masking, repeatedQueryThreshold: 4);
                using var innerConnection = new TestConnection();
                using var connection = CreateConnection(innerConnection, context);

                // 値の書式化で例外が発生しても、クエリは実行され、数え続ける。
                string commandText = $"SELECT A FROM T WHERE X = {name}";
                ExecuteScalar(connection, commandText, command => AddParameter(command, name, new FormatFailingValue(), DbType.Object));
                ExecuteScalar(connection, commandText, command => AddParameter(command, name, new FormatFailingValue(), DbType.Object));
                ExecuteScalar(connection, commandText, command => AddParameter(command, name, 1, DbType.Int32));
                Assert.Empty(detected);

                ExecuteScalar(connection, commandText, command => AddParameter(command, name, new FormatFailingValue(), DbType.Object));
                var details = Assert.Single(detected);
                Assert.Equal(4, details.ExecutionCount);
                Assert.Equal(2, details.DistinctParameterSetCount);
            }
        }

        private sealed class FormatFailingValue
        {
            public override string ToString() => throw new InvalidOperationException();
        }

        [Fact]
        public void DistinctParameterSetCountIsNotConfusedByEmbeddedSeparators()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            // Object の文字列は引用符で囲まずに書式化されるため、値に含まれる文字が値の区切りと紛れないことを確かめる。
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = @p0 AND Y = @p1", command =>
            {
                AddParameter(command, "@p0", "a\0b", DbType.Object);
                AddParameter(command, "@p1", "c", DbType.Object);
            });
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = @p0 AND Y = @p1", command =>
            {
                AddParameter(command, "@p0", "a", DbType.Object);
                AddParameter(command, "@p1", "b\0c", DbType.Object);
            });
            Assert.Equal(2, Assert.Single(detected).DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountTreatsNullAndDBNullAsSameValue()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T WHERE X = @p0", command => AddParameter(command, "@p0", null, DbType.Int32));
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = @p0", command => AddParameter(command, "@p0", DBNull.Value, DbType.Int32));
            Assert.Equal(1, Assert.Single(detected).DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountComparesArrayElements()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 3);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            ExecuteScalar(connection, "SELECT A FROM T WHERE X = ANY(@p0)", command => AddParameter(command, "@p0", new[] { 1, 2 }, DbType.Object));
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = ANY(@p0)", command => AddParameter(command, "@p0", new[] { 1, 2 }, DbType.Object));
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = ANY(@p0)", command => AddParameter(command, "@p0", new[] { 2, 1 }, DbType.Object));
            Assert.Equal(2, Assert.Single(detected).DistinctParameterSetCount);
        }

        [Fact]
        public void DistinctParameterSetCountComparesOnlyBinaryPrefix()
        {
            var detected = new List<RepeatedQueryDetails>();
            var context = new TracingContext(CreateTraceHandler(detected.Add), repeatedQueryThreshold: 2);
            using var innerConnection = new TestConnection();
            using var connection = CreateConnection(innerConnection, context);

            // バイナリは先頭 32 バイトと長さで書式化するため、それより後ろだけが違う値は同じとして数える (許容している制限)。
            var bytes1 = new byte[40];
            var bytes2 = new byte[40];
            bytes2[35] = 1;
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = @p0", command => AddParameter(command, "@p0", bytes1, DbType.Binary));
            ExecuteScalar(connection, "SELECT A FROM T WHERE X = @p0", command => AddParameter(command, "@p0", bytes2, DbType.Binary));
            Assert.Equal(1, Assert.Single(detected).DistinctParameterSetCount);
        }
    }
}
