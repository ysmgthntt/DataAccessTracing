using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class DataAccessTracingOptionsTest
    {
        [Fact]
        public void LongOpenConnectionThresholdIsDisabledByDefault()
        {
            Assert.Equal(TimeSpan.Zero, DataAccessTrace.DefaultOptions.LongOpenConnectionThreshold);
            Assert.Equal(TimeSpan.Zero, new DataAccessTracingOptions().LongOpenConnectionThreshold);
            Assert.Equal(TimeSpan.Zero, new TracingProviderFactory(TestProviderFactory.Instance).ContextStore.Current.LongOpenConnectionThreshold);
        }

        [Fact]
        public void LongOpenConnectionThresholdIsValidatedWhenSet()
        {
            var options = new DataAccessTracingOptions { LongOpenConnectionThreshold = TimeSpan.FromSeconds(30) };
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.LongOpenConnectionThreshold = TimeSpan.FromTicks(-1));
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.LongOpenConnectionThreshold = TimeSpan.FromSeconds(-1));
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.LongOpenConnectionThreshold = TimeSpan.FromMilliseconds(int.MaxValue + 1.0));
            Assert.Equal(TimeSpan.FromSeconds(30), options.LongOpenConnectionThreshold);

            options.LongOpenConnectionThreshold = TimeSpan.FromMilliseconds(int.MaxValue);
            Assert.Equal(TimeSpan.FromMilliseconds(int.MaxValue), options.LongOpenConnectionThreshold);
            options.LongOpenConnectionThreshold = TimeSpan.Zero;
            Assert.Equal(TimeSpan.Zero, options.LongOpenConnectionThreshold);

            Assert.Throws<ArgumentOutOfRangeException>("value", () => DataAccessTrace.DefaultOptions.LongOpenConnectionThreshold = TimeSpan.FromSeconds(-1));
            Assert.Equal(TimeSpan.Zero, DataAccessTrace.DefaultOptions.LongOpenConnectionThreshold);
        }

        [Fact]
        public void LongOpenConnectionThresholdIsCopiedWhenFactoryIsCreated()
        {
            var options = new DataAccessTracingOptions { LongOpenConnectionThreshold = TimeSpan.FromSeconds(30) };
            var copied = new DataAccessTracingOptions(options);
            Assert.Equal(TimeSpan.FromSeconds(30), copied.LongOpenConnectionThreshold);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.LongOpenConnectionThreshold = TimeSpan.Zero;
            Assert.Equal(TimeSpan.FromSeconds(30), factory.ContextStore.Current.LongOpenConnectionThreshold);
            // パラメーター検証の切り替えで TracingContext が作り直されても維持される。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.Equal(TimeSpan.FromSeconds(30), factory.ContextStore.Current.LongOpenConnectionThreshold);
        }

        [Fact]
        public void LongRunningTransactionThresholdIsDisabledByDefault()
        {
            Assert.Equal(TimeSpan.Zero, DataAccessTrace.DefaultOptions.LongRunningTransactionThreshold);
            Assert.Equal(TimeSpan.Zero, new DataAccessTracingOptions().LongRunningTransactionThreshold);
            Assert.Equal(TimeSpan.Zero, new TracingProviderFactory(TestProviderFactory.Instance).ContextStore.Current.LongRunningTransactionThreshold);
        }

        [Fact]
        public void LongRunningTransactionThresholdIsValidatedWhenSet()
        {
            var options = new DataAccessTracingOptions { LongRunningTransactionThreshold = TimeSpan.FromSeconds(30) };
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.LongRunningTransactionThreshold = TimeSpan.FromTicks(-1));
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.LongRunningTransactionThreshold = TimeSpan.FromMilliseconds(int.MaxValue + 1.0));
            Assert.Equal(TimeSpan.FromSeconds(30), options.LongRunningTransactionThreshold);

            options.LongRunningTransactionThreshold = TimeSpan.FromMilliseconds(int.MaxValue);
            Assert.Equal(TimeSpan.FromMilliseconds(int.MaxValue), options.LongRunningTransactionThreshold);
            options.LongRunningTransactionThreshold = TimeSpan.Zero;
            Assert.Equal(TimeSpan.Zero, options.LongRunningTransactionThreshold);

            Assert.Throws<ArgumentOutOfRangeException>("value", () => DataAccessTrace.DefaultOptions.LongRunningTransactionThreshold = TimeSpan.FromSeconds(-1));
            Assert.Equal(TimeSpan.Zero, DataAccessTrace.DefaultOptions.LongRunningTransactionThreshold);
        }

        [Fact]
        public void LongRunningTransactionThresholdIsCopiedWhenFactoryIsCreated()
        {
            var options = new DataAccessTracingOptions { LongRunningTransactionThreshold = TimeSpan.FromSeconds(30) };
            var copied = new DataAccessTracingOptions(options);
            Assert.Equal(TimeSpan.FromSeconds(30), copied.LongRunningTransactionThreshold);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.LongRunningTransactionThreshold = TimeSpan.Zero;
            Assert.Equal(TimeSpan.FromSeconds(30), factory.ContextStore.Current.LongRunningTransactionThreshold);
            // パラメーター検証の切り替えで TracingContext が作り直されても維持される。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.Equal(TimeSpan.FromSeconds(30), factory.ContextStore.Current.LongRunningTransactionThreshold);
        }

        [Fact]
        public void OpenConnectionCountThresholdIsDisabledByDefault()
        {
            Assert.Equal(0, DataAccessTrace.DefaultOptions.OpenConnectionCountThreshold);
            Assert.Equal(0, new DataAccessTracingOptions().OpenConnectionCountThreshold);
            Assert.Null(new TracingProviderFactory(TestProviderFactory.Instance).ContextStore.Current.OpenConnectionCounter);
        }

        [Fact]
        public void OpenConnectionCountThresholdIsValidatedWhenSet()
        {
            var options = new DataAccessTracingOptions { OpenConnectionCountThreshold = 50 };
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.OpenConnectionCountThreshold = -1);
            // 1 は接続を開くたびに通知されるため、受け付けない。
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.OpenConnectionCountThreshold = 1);
            Assert.Equal(50, options.OpenConnectionCountThreshold);

            options.OpenConnectionCountThreshold = 2;
            Assert.Equal(2, options.OpenConnectionCountThreshold);
            options.OpenConnectionCountThreshold = int.MaxValue;
            Assert.Equal(int.MaxValue, options.OpenConnectionCountThreshold);
            options.OpenConnectionCountThreshold = 0;
            Assert.Equal(0, options.OpenConnectionCountThreshold);

            Assert.Throws<ArgumentOutOfRangeException>("value", () => DataAccessTrace.DefaultOptions.OpenConnectionCountThreshold = -1);
            Assert.Throws<ArgumentOutOfRangeException>("value", () => DataAccessTrace.DefaultOptions.OpenConnectionCountThreshold = 1);
            Assert.Equal(0, DataAccessTrace.DefaultOptions.OpenConnectionCountThreshold);
        }

        [Fact]
        public void OpenConnectionCountThresholdIsCopiedWhenFactoryIsCreated()
        {
            var options = new DataAccessTracingOptions { OpenConnectionCountThreshold = 50 };
            var copied = new DataAccessTracingOptions(options);
            Assert.Equal(50, copied.OpenConnectionCountThreshold);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.OpenConnectionCountThreshold = 0;
            var counter = Assert.IsType<OpenConnectionCounter>(factory.ContextStore.Current.OpenConnectionCounter);
            // 作成後にオプションを変更しても、作成時の閾値 50 で判定される。
            for (int i = 1; i < 50; i++)
                Assert.False(counter.Increment(out _, out _));
            Assert.True(counter.Increment(out int count, out _));
            Assert.Equal(50, count);
            // パラメーター検証の切り替えで TracingContext が作り直されても、同じカウンターが引き継がれる。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.Same(counter, factory.ContextStore.Current.OpenConnectionCounter);
        }

        [Fact]
        public void RepeatedQueryThresholdIsDisabledByDefault()
        {
            Assert.Equal(0, DataAccessTrace.DefaultOptions.RepeatedQueryThreshold);
            Assert.Equal(0, new DataAccessTracingOptions().RepeatedQueryThreshold);
            Assert.Equal(0, new TracingProviderFactory(TestProviderFactory.Instance).ContextStore.Current.RepeatedQueryThreshold);
        }

        [Fact]
        public void RepeatedQueryThresholdIsValidatedWhenSet()
        {
            var options = new DataAccessTracingOptions { RepeatedQueryThreshold = 10 };
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.RepeatedQueryThreshold = -1);
            // 1 回だけの実行は繰り返しではないため、 1 は受け付けない。
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.RepeatedQueryThreshold = 1);
            Assert.Equal(10, options.RepeatedQueryThreshold);

            options.RepeatedQueryThreshold = 2;
            Assert.Equal(2, options.RepeatedQueryThreshold);
            options.RepeatedQueryThreshold = int.MaxValue;
            Assert.Equal(int.MaxValue, options.RepeatedQueryThreshold);
            options.RepeatedQueryThreshold = 0;
            Assert.Equal(0, options.RepeatedQueryThreshold);

            Assert.Throws<ArgumentOutOfRangeException>("value", () => DataAccessTrace.DefaultOptions.RepeatedQueryThreshold = -1);
            Assert.Throws<ArgumentOutOfRangeException>("value", () => DataAccessTrace.DefaultOptions.RepeatedQueryThreshold = 1);
            Assert.Equal(0, DataAccessTrace.DefaultOptions.RepeatedQueryThreshold);
        }

        [Fact]
        public void RepeatedQueryThresholdIsCopiedWhenFactoryIsCreated()
        {
            var options = new DataAccessTracingOptions { RepeatedQueryThreshold = 10 };
            Assert.Equal(10, new DataAccessTracingOptions(options).RepeatedQueryThreshold);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.RepeatedQueryThreshold = 0;
            Assert.Equal(10, factory.ContextStore.Current.RepeatedQueryThreshold);
            // パラメーター検証の切り替えで TracingContext が作り直されても維持される。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.Equal(10, factory.ContextStore.Current.RepeatedQueryThreshold);
            // 既定値には影響しない。
            Assert.Equal(0, DataAccessTrace.DefaultOptions.RepeatedQueryThreshold);
        }

        [Fact]
        public void LiteralInsteadOfParameterDetectionIsDisabledByDefault()
        {
            Assert.False(DataAccessTrace.DefaultOptions.IsLiteralInsteadOfParameterDetectionEnabled);
            Assert.False(new DataAccessTracingOptions().IsLiteralInsteadOfParameterDetectionEnabled);
            Assert.Null(new TracingProviderFactory(TestProviderFactory.Instance).ContextStore.Current.LiteralVariationTracker);
        }

        [Fact]
        public void LiteralInsteadOfParameterDetectionIsCopiedWhenFactoryIsCreated()
        {
            var options = new DataAccessTracingOptions { IsLiteralInsteadOfParameterDetectionEnabled = true };
            Assert.True(new DataAccessTracingOptions(options).IsLiteralInsteadOfParameterDetectionEnabled);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.IsLiteralInsteadOfParameterDetectionEnabled = false;
            var tracker = Assert.IsType<LiteralVariationTracker>(factory.ContextStore.Current.LiteralVariationTracker);
            // パラメーター検証の切り替えで TracingContext が作り直されても、同じトラッカーが引き継がれる。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.Same(tracker, factory.ContextStore.Current.LiteralVariationTracker);
            // 既定値には影響しない。
            Assert.False(DataAccessTrace.DefaultOptions.IsLiteralInsteadOfParameterDetectionEnabled);
        }
    }
}
