using System.Reflection;
using System.Runtime.CompilerServices;
using DataAccessTracing;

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
                return DataAccessTrace.GetCallerMethod(2, context);
            var method = Call(depth - 1, context);
            GC.KeepAlive(context);
            return method;
        }
    }
}
