#if REPEATED_QUERY_DETECTION || UNPARAMETERIZED_QUERY_DETECTION
#if NET
using System.Runtime.InteropServices;
#endif
using System.Security.Cryptography;
#if !NET
using System.Text;
#endif

namespace DataAccessTracing.Internal
{
    // 内部で比べるだけのキーを、文字列の SHA-256 の先頭 8 バイトで作る。
    internal static class HashKey
    {
        internal static long Compute(string text)
        {
#if NET
            // キーは公開せず同じプロセス内でだけ比べるため、エンコードを問わない。
            // UTF-8 に変換せずに文字列の UTF-16 のメモリをそのままハッシュにし、出力先もスタックに確保して、割り当てをなくす。
            Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(MemoryMarshal.AsBytes(text.AsSpan()), hash);
            return MemoryMarshal.Read<long>(hash);
#else
            return BitConverter.ToInt64(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0);
#endif
        }
    }
}
#endif
