#if REPEATED_QUERY_DETECTION || UNPARAMETERIZED_QUERY_DETECTION
#if NET
using System.Buffers;
using System.Runtime.InteropServices;
#endif
using System.Security.Cryptography;
using System.Text;

namespace DataAccessTracing.Internal
{
    // 内部で比べるだけのキーを、 UTF-8 にした文字列の SHA-256 の先頭 8 バイトで作る。
    internal static class HashKey
    {
        internal static long Compute(string text)
        {
#if NET
            // UTF-16 のままハッシュにすると、 ASCII がほとんどの SQL ではバイト数が 2 倍になり、変換するより遅くなるため、 UTF-8 にする。
            // 変換先は ArrayPool から借り、出力先はスタックに確保して、割り当てをなくす。
            // 借りた配列はほかの処理でも使われるため、マスキング前の値などが平文で残らないよう、書き込んだ範囲を消してから返す。
            byte[] buffer = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(text.Length));
            int length = 0;
            try
            {
                length = Encoding.UTF8.GetBytes(text, buffer);
                Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
                SHA256.HashData(buffer.AsSpan(0, length), hash);
                return MemoryMarshal.Read<long>(hash);
            }
            finally
            {
                buffer.AsSpan(0, length).Clear();
                ArrayPool<byte>.Shared.Return(buffer);
            }
#else
            return BitConverter.ToInt64(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0);
#endif
        }
    }
}
#endif
