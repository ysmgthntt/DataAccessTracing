using System.Data.Common;
using System.Runtime.CompilerServices;
using DataAccessTracing;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Tests
{
    public partial class DataAccessTracingOptionsTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
    {
        [Fact]
        public void DefaultOptionsIsReadOnlySingleInstance()
        {
            Assert.Same(DataAccessTrace.DefaultOptions, DataAccessTrace.DefaultOptions);
            Assert.Null(typeof(DataAccessTrace).GetProperty(nameof(DataAccessTrace.DefaultOptions))!.GetSetMethod(true));
            Assert.True(typeof(DataAccessTracingOptions).IsSealed);
            Assert.NotSame(DataAccessTrace.DefaultOptions, new DataAccessTracingOptions());
        }

        [Fact]
        public void NewOptionsCopyDefaultOptions()
        {
            // 他のテストが変更しない項目で確認する。
            var defaults = DataAccessTrace.DefaultOptions;
            var options = new DataAccessTracingOptions();
            Assert.Equal(defaults.ParameterBindingMode, options.ParameterBindingMode);
            Assert.Same(defaults.SensitiveParameterNameKeywords, options.SensitiveParameterNameKeywords);
            Assert.Equal(defaults.IsParameterInfoValueMaskingEnabled, options.IsParameterInfoValueMaskingEnabled);

            // 通常のオプションの変更は既定値に影響しない。
            var defaultKeywords = defaults.SensitiveParameterNameKeywords;
            options.ParameterBindingMode = ParameterBindingMode.OraclePositional;
            options.SensitiveParameterNameKeywords = ["custom"];
            options.IsParameterInfoValueMaskingEnabled = !options.IsParameterInfoValueMaskingEnabled;
            Assert.Equal(ParameterBindingMode.Named, defaults.ParameterBindingMode);
            Assert.Same(defaultKeywords, defaults.SensitiveParameterNameKeywords);
            Assert.NotEqual(options.IsParameterInfoValueMaskingEnabled, defaults.IsParameterInfoValueMaskingEnabled);
        }

        [Fact]
        public void ParameterBindingModeIsValidatedWhenSet()
        {
            var options = new DataAccessTracingOptions { ParameterBindingMode = ParameterBindingMode.Positional };
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.ParameterBindingMode = (ParameterBindingMode)999);
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.ParameterBindingMode = (ParameterBindingMode)(-1));
            Assert.Equal(ParameterBindingMode.Positional, options.ParameterBindingMode);

            options.ParameterBindingMode = ParameterBindingMode.NamedCaseSensitive;
            Assert.Equal(ParameterBindingMode.NamedCaseSensitive, options.ParameterBindingMode);
        }

        [Fact]
        public void SensitiveParameterNameKeywordsRejectsNull()
        {
            var options = new DataAccessTracingOptions();
            var keywords = options.SensitiveParameterNameKeywords;
            Assert.Throws<ArgumentNullException>("value", () => options.SensitiveParameterNameKeywords = null!);
            Assert.Same(keywords, options.SensitiveParameterNameKeywords);
        }

        [Fact]
        public void StackTraceExcludedNamespacePrefixesRejectsNull()
        {
            var options = new DataAccessTracingOptions();
            var prefixes = options.StackTraceExcludedNamespacePrefixes;
            Assert.Throws<ArgumentNullException>("value", () => options.StackTraceExcludedNamespacePrefixes = null!);
            Assert.Same(prefixes, options.StackTraceExcludedNamespacePrefixes);
        }

        [Fact]
        public void DefaultOptionsValidateValuesWithoutChangingThem()
        {
            var defaults = DataAccessTrace.DefaultOptions;
            var keywords = defaults.SensitiveParameterNameKeywords;
            Assert.Throws<ArgumentNullException>("value", () => defaults.TraceHandler = null!);
            Assert.Throws<ArgumentOutOfRangeException>("value", () => defaults.ParameterBindingMode = (ParameterBindingMode)999);
            Assert.Throws<ArgumentNullException>("value", () => defaults.SensitiveParameterNameKeywords = null!);
            Assert.Throws<ArgumentException>("value", () => defaults.SensitiveParameterNameKeywords = new string[] { null! });
            Assert.Throws<ArgumentException>("value", () => defaults.SensitiveParameterNameKeywords = [""]);
            Assert.Throws<ArgumentNullException>("value", () => defaults.ValidationSuppressedCommandTextHashes = null!);
            Assert.Throws<ArgumentException>("value", () => defaults.ValidationSuppressedCommandTextHashes = ["e004ebd5b5532a4b:UnknownReason"]);
            Assert.Throws<ArgumentNullException>("value", () => defaults.ValidationSuppressedCallerMethods = null!);
            Assert.Throws<ArgumentException>("value", () => defaults.ValidationSuppressedCallerMethods = ["Get"]);
            Assert.NotNull(defaults.TraceHandler);
            Assert.Equal(ParameterBindingMode.Named, defaults.ParameterBindingMode);
            Assert.Same(keywords, defaults.SensitiveParameterNameKeywords);
            Assert.Empty(defaults.ValidationSuppressedCommandTextHashes);
            Assert.Empty(defaults.ValidationSuppressedCallerMethods);
        }

        [Fact]
        public void HandlerAndOptionsConstructorIsNotPublic()
        {
            Assert.Null(typeof(TracingProviderFactory).GetConstructor([typeof(DbProviderFactory), typeof(DataAccessTraceHandler), typeof(DataAccessTracingOptions)]));
#if LIBRARY_NET
            Assert.Null(typeof(TracingDataSource).GetConstructor([typeof(DbDataSource), typeof(DataAccessTraceHandler), typeof(DataAccessTracingOptions)]));
#endif
        }

        [Fact]
        public void BindingModeIsOnlyExposedThroughOptions()
        {
            Assert.Null(typeof(TracingProviderFactory).GetProperty(nameof(DataAccessTracingOptions.ParameterBindingMode)));
#if LIBRARY_NET
            Assert.Null(typeof(TracingDataSource).GetProperty(nameof(DataAccessTracingOptions.ParameterBindingMode)));
#endif
            Assert.NotNull(typeof(TracingProviderFactory).GetProperty(nameof(TracingProviderFactory.IsParameterValidationEnabled)));
        }
    }
}

#pragma warning disable IDE0130
namespace TracingOptionsExcluded
{
    internal static class Caller
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbConnection CreateConnection(TracingProviderFactory factory) => factory.CreateConnection()!;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbCommand CreateCommand(DbConnection connection) => connection.CreateCommand();
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Execute(DbCommand command) => command.ExecuteNonQuery();
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbDataAdapter CreateAdapter(TracingProviderFactory factory) => factory.CreateDataAdapter()!;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbCommandBuilder CreateBuilder(TracingProviderFactory factory) => factory.CreateCommandBuilder()!;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbTransaction BeginTransaction(DbConnection connection) => connection.BeginTransaction();
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbDataReader ExecuteReader(DbCommand command) => command.ExecuteReader();
#if LIBRARY_NET
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static TracingDataSource CreateSource(DbDataSource inner, DataAccessTracingOptions options) => new(inner, options);
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbDataSource CreateSource(TracingProviderFactory factory) => factory.CreateDataSource("test");
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbBatch CreateBatch(TracingDataSource source) => source.CreateBatch();
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ExecuteBatch(DbBatch batch) => batch.ExecuteNonQuery();
#endif
    }
}
