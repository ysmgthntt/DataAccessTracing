using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using DataAccessTracing;
using DataAccessTracing.Internal;

#pragma warning disable IDE0130

// プレフィックスの判定で除外されるフレームを作るため、System 名前空間に置く。
namespace System.Benchmarks
{
    internal static class FrameNester
    {
        // 指定した数のフレームを重ねてから GetCallerMethod を呼ぶ。
        // 末尾呼び出しの最適化でフレームがなくならないよう、呼び出し後に GC.KeepAlive を置く。
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static MethodBase? Call(int depth, TracingContext context)
        {
            if (depth == 0)
                return CallerMethodResolver.GetCallerMethod(2, context);
            var method = Call(depth - 1, context);
            GC.KeepAlive(context);
            return method;
        }

        // Call と同じ深さで、スタックトレースの取得だけを行う。
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static StackTrace CaptureStackTrace(int depth)
        {
            if (depth == 0)
                return CaptureStackTraceCore();
            var trace = CaptureStackTrace(depth - 1);
            GC.KeepAlive(trace);
            return trace;
        }

        // GetCallerMethod の呼び出しとフレーム数をそろえるため、別のメソッドで取得する。
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static StackTrace CaptureStackTraceCore() => new();
    }
}
