using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace DataAccessTracing.Internal
{
    // スタックトレースから、このアセンブリと除外対象の名前空間を除いた利用者の呼び出し元メソッドを特定する。
    internal static class CallerMethodResolver
    {
        // startFrameCount にはフレーム 0 (このメソッド) と フレーム 1 (呼び出し元。必ずこのアセンブリ内) を飛ばす 2 を指定する。
        // 呼び出し元がインライン化されてフレーム数が変わっても、このアセンブリのフレームはループ内で読み飛ばされるため、
        // 2 であれば利用者のフレームを飛ばしてしまうことはない。
        // このメソッド自体がインライン化されるとフレーム 0 が呼び出し元になってしまうため、 NoInlining で保証する。
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static MethodBase? GetCallerMethod(int startFrameCount, TracingContext context)
            // 飛ばすフレーム数を StackTrace のコンストラクターに渡すと、 .NET Framework では時間も割り当ても増え、
            // .NET でも速くならないため、すべて取得してからループの開始位置で飛ばす。
            => context.IsCallerMethodCaptureEnabled ? FindCallerMethod(new StackTrace(), startFrameCount, context) : null;

        // 1 回だけ取得したスタックトレースから、設定ごとに呼び出し元を特定する場合は、これを直接使う。
        // 取得が無効な場合はスタックトレースも不要なため、 IsCallerMethodCaptureEnabled は取得する前に呼び出し側で判定する。
        internal static MethodBase? FindCallerMethod(StackTrace trace, int startFrameCount, TracingContext context)
        {
            static bool StartsWithAny(string value, string[] prefixes)
            {
                foreach (var prefix in prefixes)
                {
                    if (value.StartsWith(prefix, StringComparison.Ordinal))
                        return true;
                }
                return false;
            }

            var excludedPrefixes = context.StackTraceExcludedNamespacePrefixes;

            var thisAssembly = typeof(CallerMethodResolver).Assembly;
            for (int index = startFrameCount; index < trace.FrameCount; index++)
            {
                var method = trace.GetFrame(index)?.GetMethod();
                if (method is null or { DeclaringType: null })
                    continue;
                var declaringType = method.DeclaringType;
                if (declaringType.Assembly == thisAssembly)
                    continue;
                // lambda method, anonymous type method, etc. are skipped.
                if (declaringType.Name.StartsWith("<>", StringComparison.Ordinal))
                    continue;
                var typeName = declaringType.FullName;
                if (typeName is null || StartsWithAny(typeName, excludedPrefixes))
                    continue;
#if !NET35
                if (context.IsAsyncCallerMethodResolutionEnabled)
                    return ResolveAsyncMethod(method);
#endif
                return method;
            }
            return null;
        }

#if !NET35
        // メソッドの列挙と属性の取得は重いため、ステートマシンの型ごとに結果 (見つからない場合は null) をキャッシュする。
        // collectible なアセンブリのアンロードを妨げないよう、型を弱参照で持つ ConditionalWeakTable を使う。
        // 型が回収されると対応する結果も回収されるため、アセンブリを読み込み直してもキャッシュが増え続けることはない。
        private static readonly ConditionalWeakTable<Type, MethodBase?> s_asyncMethodCache = new();

        // async メソッドのフレームはコンパイラが生成したステートマシンの MoveNext になるため、元の async メソッドに置き換える。
        // 外側の型のメソッドに付いた StateMachineAttribute の StateMachineType で特定する。
        private static MethodBase ResolveAsyncMethod(MethodBase method)
        {
            var stateMachineType = method.DeclaringType;
            if (stateMachineType is null || !typeof(IAsyncStateMachine).IsAssignableFrom(stateMachineType))
                return method;
            // 属性にはオープンジェネリック型が記録されるため、ジェネリックの場合は型定義にそろえる。
            if (stateMachineType.IsGenericType)
                stateMachineType = stateMachineType.GetGenericTypeDefinition();
            return s_asyncMethodCache.GetValue(stateMachineType, FindAsyncMethod) ?? method;
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0220")]
        private static MethodBase? FindAsyncMethod(Type stateMachineType)
        {
            var parentType = stateMachineType.DeclaringType;
            // async ラムダの元のメソッドはクロージャーの型にあり、GetCallerMethod が読み飛ばす対象になる。
            // 読み飛ばすと await 後には利用者のフレームが残っていないため、外側のメソッド名を型名に含む MoveNext のままにする。
            if (parentType is null || parentType.Name.StartsWith("<>", StringComparison.Ordinal))
                return null;

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            foreach (var candidate in parentType.GetMethods(flags))
            {
                foreach (StateMachineAttribute attribute in candidate.GetCustomAttributes(typeof(StateMachineAttribute), false))
                {
                    if (attribute.StateMachineType == stateMachineType)
                        return candidate;
                }
            }
            return null;
        }
#endif
    }
}
