namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>PNGで使う検査値（CRC-32とAdler-32）。</summary>
    internal static unsafe class Checksums
    {
        const uint AdlerModulo = 65521;
        static readonly uint[] CrcTable = BuildCrcTable();

        static uint[] BuildCrcTable()
        {
            var table = new uint[8 * 256];
            for (uint i = 0; i < 256; i++)
            {
                var c = i;
                for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ c >> 1 : c >> 1;
                table[i] = c;
            }
            for (var i = 0; i < 256; i++)
                for (var t = 1; t < 8; t++)
                    table[t * 256 + i] = table[(t - 1) * 256 + i] >> 8 ^ table[table[(t - 1) * 256 + i] & 255];
            return table;
        }

        /// <summary>CRC-32。続きを計算するときは前の戻り値を渡す。</summary>
        public static uint Crc32(byte[] data, int offset, int count, uint crc = 0)
        {
            crc = ~crc;
            fixed (uint* table = CrcTable)
            fixed (byte* start = data)
            {
                var p = start + offset;
                for (; count >= 8; count -= 8, p += 8)
                {
                    var low = *(uint*)p ^ crc;
                    var high = *(uint*)(p + 4);
                    crc = table[7 * 256 + (low & 255)] ^ table[6 * 256 + (low >> 8 & 255)] ^ table[5 * 256 + (low >> 16 & 255)] ^ table[4 * 256 + (low >> 24)] ^
                          table[3 * 256 + (high & 255)] ^ table[2 * 256 + (high >> 8 & 255)] ^ table[256 + (high >> 16 & 255)] ^ table[high >> 24];
                }
                for (; count > 0; count--, p++) crc = table[(crc ^ *p) & 255] ^ crc >> 8;
            }
            return ~crc;
        }

        public static uint Adler32(byte* data, long count)
        {
            uint a = 1, b = 0;
            while (count > 0)
            {
                var n = count > 5552 ? 5552 : (int)count;
                count -= n;
                for (; n > 0; n--)
                {
                    a += *data++;
                    b += a;
                }
                a %= AdlerModulo;
                b %= AdlerModulo;
            }
            return b << 16 | a;
        }

        /// <summary>前半の値と後半の値（後半の長さつき）から、つなげた全体の値を求める。</summary>
        public static uint CombineAdler32(uint first, uint second, long secondLength)
        {
            ulong a1 = first & 0xFFFF, b1 = first >> 16, a2 = second & 0xFFFF, b2 = second >> 16;
            var length = (ulong)(secondLength % AdlerModulo);
            var a = (a1 + a2 + AdlerModulo - 1) % AdlerModulo;
            var b = (b1 + b2 + length * a1 + AdlerModulo - length) % AdlerModulo;
            return (uint)(b << 16 | a);
        }
    }
}
