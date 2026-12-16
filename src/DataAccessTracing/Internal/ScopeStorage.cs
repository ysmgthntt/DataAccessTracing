#if REPEATED_COMMAND_DETECTION
#if NET45
using System.Runtime.Remoting;
using System.Runtime.Remoting.Messaging;
#endif
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Internal
{
    // 現在のスコープ (ambient) の保持方法はターゲットごとに異なるため、このクラスに閉じ込める。
    internal static class ScopeStorage
    {
#if NET35
        // .NET Framework 3.5 には async がなく、処理の流れはスレッドと一致するため、スレッドごとに保持する。
        [field: ThreadStatic]
        internal static DataAccessTraceScope? Current { get; set; }
#elif NET45
        // AsyncLocal は .NET Framework 4.6 以降のため、非同期の流れに乗る論理呼び出しコンテキストに保持する。
        // AppDomain をまたぐ呼び出しでシリアル化されないよう、ObjectHandle で包む (net45 版の System.Diagnostics.Activity と同じ方法)。
        private const string Key = "DataAccessTracing.Diagnostics.DataAccessTraceScope.Current";

        internal static DataAccessTraceScope? Current
        {
            get => (CallContext.LogicalGetData(Key) as ObjectHandle)?.Unwrap() as DataAccessTraceScope;
            set => CallContext.LogicalSetData(Key, value is null ? null : new ObjectHandle(value));
        }
#else
        private static readonly AsyncLocal<DataAccessTraceScope?> s_current = new();

        internal static DataAccessTraceScope? Current
        {
            get => s_current.Value;
            set => s_current.Value = value;
        }
#endif
    }
}
#endif
