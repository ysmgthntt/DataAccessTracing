#if NET
using System.Buffers;
using System.Buffers.Text;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
#endif
using System.Security.Cryptography;
using System.Text;

namespace DataAccessTracing.Internal
{
    // UTF-8 にした文字列の SHA-256 の先頭 8 バイトを、実行環境のバイト順で long にしたキーを作る。
    internal static class HashKey
    {
        internal static long Compute(string text)
        {
#if NET
            return ComputeCore(text);
#else
            return BitConverter.ToInt64(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0);
#endif
        }

#if REPEATED_QUERY_DETECTION
        // StringBuilder から連結文字列を作らずにハッシュを作る。
        internal static long Compute(StringBuilder text)
        {
#if NET
            int length = text.Length;
            char[] buffer = ArrayPool<char>.Shared.Rent(length);
            try
            {
                text.CopyTo(0, buffer, 0, length);
                return ComputeCore(buffer.AsSpan(0, length));
            }
            finally
            {
                buffer.AsSpan(0, length).Clear();
                ArrayPool<char>.Shared.Return(buffer);
            }
#else
            return Compute(text.ToString());
#endif
        }
#endif

#if UNPARAMETERIZED_QUERY_DETECTION
        // 各要素を「長さ:値」の形で連結した文字列のハッシュを作る。
        internal static long ComputeLengthPrefixed(string[] parts)
        {
#if NET
            // 「長さ:」の最大のバイト数 (int の最大 10 桁と : の 1 文字)。
            const int MaxPrefixLength = 11;

            int maxLength = 0;
            foreach (string part in parts)
                maxLength += MaxPrefixLength + Encoding.UTF8.GetMaxByteCount(part.Length);

            byte[] buffer = ArrayPool<byte>.Shared.Rent(maxLength);
            int length = 0;
            try
            {
                foreach (string part in parts)
                {
                    Utf8Formatter.TryFormat(part.Length, buffer.AsSpan(length), out int written);
                    length += written;
                    buffer[length++] = (byte)':';
                    length += Encoding.UTF8.GetBytes(part, buffer.AsSpan(length));
                }
                return HashUtf8(buffer.AsSpan(0, length));
            }
            finally
            {
                buffer.AsSpan(0, length).Clear();
                ArrayPool<byte>.Shared.Return(buffer);
            }
#else
            var sb = new StringBuilder();
            foreach (string part in parts)
                sb.Append(part.Length).Append(':').Append(part);
            return Compute(sb.ToString());
#endif
        }
#endif

#if NET
        // UTF-16 のままハッシュにすると、 ASCII がほとんどの SQL ではバイト数が 2 倍になり、変換するより遅くなるため、 UTF-8 にする。
        // 変換先は ArrayPool から借り、出力先はスタックに確保して、割り当てをなくす。
        // 借りた配列はほかの処理でも使われるため、マスキング前の値などが平文で残らないよう、書き込んだ範囲を消してから返す (このクラスのほかの借りた配列も同じ)。
        private static long ComputeCore(ReadOnlySpan<char> text)
        {
            byte[] buffer = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(text.Length));
            int length = 0;
            try
            {
                length = Encoding.UTF8.GetBytes(text, buffer);
                return HashUtf8(buffer.AsSpan(0, length));
            }
            finally
            {
                buffer.AsSpan(0, length).Clear();
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        // インライン化されると、動的 PGO が有効な場合 (既定) に遅くなることがあるため、インライン化させない。
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long HashUtf8(ReadOnlySpan<byte> utf8Text)
        {
            Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
            SHA256.HashData(utf8Text, hash);
            return MemoryMarshal.Read<long>(hash);
        }
#endif
    }
}
