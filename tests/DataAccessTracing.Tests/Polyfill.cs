#if NETFRAMEWORK
#pragma warning disable IDE0130
namespace System.Diagnostics.CodeAnalysis
{
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.Property, Inherited = false)]
    internal sealed class AllowNullAttribute : Attribute
    { }
}
#endif
#if NET35
namespace DataAccessTracing.Tests
{
    internal static class AssertExtensions
    {
        extension(Assert)
        {
            public static T Throws<T>(string? paramName, Assert.ThrowsDelegate testCode)
                where T : ArgumentException
            {
                var ex = Assert.Throws<T>(testCode);
                Assert.Equal(paramName, ex.ParamName);
                return ex;
            }

            public static void Fail() => throw new Xunit.Sdk.AssertException("Assert.Fail() Failure");

            public static void Contains<T>(IEnumerable<T> collection, Func<T, bool> filter)
                => Assert.True(collection.Any(filter));

            public static void DoesNotContain<T>(IEnumerable<T> collection, Func<T, bool> filter)
                => Assert.False(collection.Any(filter));

            public static T Single<T>(IEnumerable<T> collection, Func<T, bool> predicate)
                => Assert.Single(collection.Where(predicate));

            public static void StartsWith(string expectedStartString, string actualString)
                => Assert.True(actualString.StartsWith(expectedStartString, StringComparison.Ordinal), $"Expected \"{actualString}\" to start with \"{expectedStartString}\".");
        }
    }
}
#endif
