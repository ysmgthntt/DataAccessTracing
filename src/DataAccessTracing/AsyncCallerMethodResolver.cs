#if !NET35
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace DataAccessTracing
{
    // async メソッドのフレームはコンパイラが生成したステートマシンの MoveNext になるため、元の async メソッドに置き換える。
    // 外側の型のメソッドに付いた StateMachineAttribute の StateMachineType で特定する。
    internal static class AsyncCallerMethodResolver
    {
        // メソッドの列挙と属性の取得は重いため、ステートマシンの型ごとに結果 (見つからない場合は null) をキャッシュする。
        // 型の数はプログラム中の async メソッドの数で決まるため、キャッシュが際限なく増えることはない。
        private static readonly ConcurrentDictionary<Type, MethodBase?> s_cache = new();

        internal static MethodBase Resolve(MethodBase method)
        {
            var stateMachineType = method.DeclaringType;
            if (stateMachineType is null || !typeof(IAsyncStateMachine).IsAssignableFrom(stateMachineType))
                return method;
            // 属性にはオープンジェネリック型が記録されるため、ジェネリックの場合は型定義にそろえる。
            if (stateMachineType.IsGenericType)
                stateMachineType = stateMachineType.GetGenericTypeDefinition();
            return s_cache.GetOrAdd(stateMachineType, FindAsyncMethod) ?? method;
        }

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
    }
}
#endif
