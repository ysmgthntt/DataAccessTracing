#if !NET35
using System.Reflection;
using System.Runtime.Versioning;
#endif

namespace DataAccessTracing.Tests
{
    public class RuntimeEnvironmentTest
    {
        [Fact]
        public void VerifyRuntimeVersion()
        {
#if NET35
            Assert.Equal(2, Environment.Version.Major);
#elif NET472
            Assert.Equal(4, Environment.Version.Major);
#elif NET11_0
            Assert.Equal(11, Environment.Version.Major);
#else
#error Unsupported target framework.
#endif
        }

        [Fact]
        public void VerifyTargetAssemblyFramework()
        {
            var assembly = typeof(DataAccessTrace).Assembly;
#if NET35
            Assert.Equal("v2.0.50727", assembly.ImageRuntimeVersion);
#elif NET472
            Assert.Equal(".NETFramework,Version=v4.5", assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName);
#elif LIBRARY_NET
            Assert.Equal(".NETCoreApp,Version=v8.0", assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName);
#elif NET
            Assert.Equal(".NETStandard,Version=v2.1", assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName);
#else
#error Unsupported target framework.
#endif
        }
    }
}
