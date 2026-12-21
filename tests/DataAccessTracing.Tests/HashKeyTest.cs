using DataAccessTracing.Internal;

namespace DataAccessTracing.Tests
{
    public class HashKeyTest
    {
        [Fact]
        public void ComputeReturnsFirst8BytesOfUtf8Sha256()
        {
            // UTF-8 で 2 バイト以上になる文字 (é と あ) を含め、どのランタイムでも UTF-8 にしてからハッシュにすることを確かめる。
            // 先頭 8 バイトは PowerShell で計算した値: [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("SELECT * FROM T WHERE Name = '`u{00E9}' AND Kana = '`u{3042}'")), 0, 8)
            // キーは実行環境のバイト順で long にするため、期待値も同じく BitConverter で変換する。
            const string text = "SELECT * FROM T WHERE Name = 'é' AND Kana = 'あ'";
            long expected = BitConverter.ToInt64([0xF9, 0x2D, 0x7A, 0x84, 0xFC, 0xBA, 0xA7, 0x38], 0);

            Assert.Equal(expected, HashKey.Compute(text));
            // 2 回目は、使い回したインスタンスや借りたバッファで計算する。
            Assert.Equal(expected, HashKey.Compute(text));
        }

        [Fact]
        public void ComputeReturnsSameKeysOnMultipleThreads()
        {
            // ハッシュのインスタンスはスレッドごとに使い回すため、同時に計算しても結果が混ざらないことを確かめる。
            string[] texts = Enumerable.Range(0, 8).Select(i => $"SELECT * FROM T WHERE A = {i}").ToArray();
            long[] expected = texts.Select(HashKey.Compute).ToArray();

            // 別のスレッドで捕捉されない例外はプロセスを終了させるため、スレッドごとに捕捉し、 Join の後で投げ直す。
            int mismatchCount = 0;
            var exceptions = new Exception?[texts.Length];
            var threads = texts.Select((text, index) => new Thread(() =>
            {
                try
                {
                    for (int i = 0; i < 1000; i++)
                    {
                        if (HashKey.Compute(text) != expected[index])
                            Interlocked.Increment(ref mismatchCount);
                    }
                }
                catch (Exception ex)
                {
                    exceptions[index] = ex;
                }
            })).ToArray();
            foreach (var thread in threads)
                thread.Start();
            foreach (var thread in threads)
                thread.Join();

            if (exceptions.FirstOrDefault(ex => ex is not null) is { } exception)
                throw exception;
            Assert.Equal(0, mismatchCount);
        }
    }
}
