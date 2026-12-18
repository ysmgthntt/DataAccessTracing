namespace DataAccessTracing.Tests
{
    // GetCallerMethod の確認と置換テストは既定の StackTraceExcludedNamespacePrefixes を前提とするため、
    // StackTraceExcludedNamespacePrefixesTest より先に終わるよう CallerMethodFixture の対象にする。
    public partial class DataAccessTraceTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
    {
        [Fact]
        public void SetDefaultTraceHandler_ThrowsArgumentNullException_WhenHandlerIsNull()
        {
            Assert.Throws<ArgumentNullException>("traceHandler", () => DataAccessTrace.SetDefaultTraceHandler(null!));
        }
    }
}
