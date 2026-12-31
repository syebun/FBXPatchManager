using System;

namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>
    /// deflateの圧縮。.NETのDeflateStreamは中のzlibの版で出力が変わるため、出力のハッシュを決められるように自前で持つ。
    /// 同じ入力なら、どの環境でも必ず同じバイト列になる。
    /// 配布済みのパッチの出力と合わなくなるので、動きを変えてはいけない（変えるときはPngWriterの版を上げ、古い版も残す）。
    /// </summary>
    internal sealed unsafe class DeflateEncoder : IDisposable
    {
        public const int WindowSize = 32768;

        const int MinMatch = 4, MaxMatch = 258, HashBits = 15, BlockTokens = 1 << 15;
        const int ChainLimit = 24, GoodLength = 32, NiceLength = 130;
        const int EndOfBlock = 256;

        static readonly byte[] LengthOrder = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };
        static readonly ushort[] LengthBase = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
        static readonly byte[] LengthExtra = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
        static readonly ushort[] DistanceBase = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577 };
        static readonly byte[] DistanceExtra = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };
        static readonly byte[] LengthSymbol = BuildLengthSymbols();
        static readonly byte[] DistanceSymbol = BuildDistanceSymbols();

        readonly NativeBuffer _memory;
        readonly int* _head;
        readonly int* _chain;
        readonly uint* _tokens;
        readonly HuffmanCode _literals = new HuffmanCode(286, 15);
        readonly HuffmanCode _distances = new HuffmanCode(30, 15);
        readonly HuffmanCode _codeLengths = new HuffmanCode(19, 7);
        readonly HuffmanCode _fixedLiterals = new HuffmanCode(288, 9);
        readonly HuffmanCode _fixedDistances = new HuffmanCode(32, 5);
        readonly byte[] _runs = new byte[320];
        readonly byte[] _runExtra = new byte[320];

        byte* _data;
        int _tokenCount;
        long _blockStart;
        byte[] _output;
        int _position;
        ulong _bits;
        int _bitCount;

        public DeflateEncoder()
        {
            _memory = new NativeBuffer(((1L << HashBits) + WindowSize + BlockTokens) * 4, false);
            _head = (int*)_memory.Pointer;
            _chain = _head + (1 << HashBits);
            _tokens = (uint*)(_chain + WindowSize);
            for (var i = 0; i < 288; i++) _fixedLiterals.Lengths[i] = (byte)(i < 144 ? 8 : i < 256 ? 9 : i < 280 ? 7 : 8);
            for (var i = 0; i < 32; i++) _fixedDistances.Lengths[i] = 5;
            _fixedLiterals.AssignCodes();
            _fixedDistances.AssignCodes();
        }

        static byte[] BuildLengthSymbols()
        {
            var table = new byte[256];
            for (var s = 0; s < LengthBase.Length; s++)
                for (var i = 0; i < 1 << LengthExtra[s] && LengthBase[s] + i <= MaxMatch; i++)
                    table[LengthBase[s] + i - 3] = (byte)s;
            return table;
        }

        static byte[] BuildDistanceSymbols()
        {
            // 0〜255は距離-1そのもの、256〜511は(距離-1)>>7で引く。
            var table = new byte[512];
            for (var s = 0; s < DistanceBase.Length; s++)
                for (var i = 0; i < 1 << DistanceExtra[s]; i++)
                {
                    var d = DistanceBase[s] + i - 1;
                    if (d < 256) table[d] = (byte)s;
                    else table[256 + (d >> 7)] = (byte)s;
                }
            return table;
        }

        static int DistanceToSymbol(int distance)
        {
            var d = distance - 1;
            return d < 256 ? DistanceSymbol[d] : DistanceSymbol[256 + (d >> 7)];
        }

        /// <summary>
        /// dataのstartからendまでを圧縮する。startより前（最大32KB）は、一致を探す辞書として使う。
        /// 最後の区切りでなければ、続きをつなげられるようにバイトの境目で終える。
        /// </summary>
        /// <param name="reserve">戻り値の先頭に空けておくバイト数。</param>
        public ArraySegment<byte> Compress(byte* data, long start, long end, bool last, int reserve)
        {
            _data = data;
            _output = new byte[reserve + (end - start) / 3 + 1024];
            _position = reserve;
            _bits = 0;
            _bitCount = 0;
            _tokenCount = 0;
            _blockStart = start;
            _literals.Reset();
            _distances.Reset();
            for (var i = 0; i < 1 << HashBits; i++) _head[i] = -1;

            var origin = Math.Max(0, start - WindowSize);
            Scan(data + origin, (int)(start - origin), (int)(end - origin), origin);

            WriteBlock(end, last);
            if (!last) WriteBits(0, 3); // 空の無圧縮ブロックで、バイトの境目にそろえる。
            FlushToByte();
            if (!last)
            {
                WriteByte(0);
                WriteByte(0);
                WriteByte(0xFF);
                WriteByte(0xFF);
            }
            var output = _output;
            _output = null;
            return new ArraySegment<byte>(output, 0, _position);
        }

        static uint HashOf(byte* p) => *(uint*)p * 2654435761u >> (32 - HashBits);

        void Insert(byte* data, int position)
        {
            var h = HashOf(data + position);
            _chain[position & (WindowSize - 1)] = _head[h];
            _head[h] = position;
        }

        void Scan(byte* data, int start, int end, long origin)
        {
            var hashEnd = end - 3;
            for (var i = 0; i < start && i < hashEnd; i++) Insert(data, i);

            var position = start;
            int length = 0, distance = 0;
            var have = false; // positionの一致を、1つ前の判断で調べ終えているか
            while (position < end)
            {
                if (!have)
                {
                    length = position < hashEnd ? FindMatch(data, position, end, MinMatch - 1, ChainLimit, out distance) : 0;
                    if (position < hashEnd) Insert(data, position);
                }
                have = false;
                if (length < MinMatch)
                {
                    AddLiteral(data[position]);
                    position++;
                    if (_tokenCount == BlockTokens) WriteBlock(origin + position, false);
                    continue;
                }

                // 次の位置の方が長く一致するなら、ここは1バイトだけそのまま送る。
                if (length < NiceLength && position + 1 < hashEnd)
                {
                    var next = FindMatch(data, position + 1, end, length, length >= GoodLength ? ChainLimit / 4 : ChainLimit, out var nextDistance);
                    Insert(data, position + 1);
                    if (next > length)
                    {
                        AddLiteral(data[position]);
                        position++;
                        if (_tokenCount == BlockTokens) WriteBlock(origin + position, false);
                        length = next;
                        distance = nextDistance;
                        have = true;
                        continue;
                    }
                    AddMatch(length, distance);
                    for (var i = 2; i < length; i++)
                        if (position + i < hashEnd) Insert(data, position + i);
                }
                else
                {
                    AddMatch(length, distance);
                    for (var i = 1; i < length; i++)
                        if (position + i < hashEnd) Insert(data, position + i);
                }
                position += length;
                if (_tokenCount == BlockTokens) WriteBlock(origin + position, false);
            }
        }

        /// <summary>bestより長い一致を探す。なければ0。</summary>
        int FindMatch(byte* data, int position, int end, int best, int chain, out int distance)
        {
            distance = 0;
            var limit = Math.Min(MaxMatch, end - position);
            if (best >= limit) return 0;
            var current = data + position;
            var first = *(uint*)current;
            var candidate = _head[HashOf(current)];
            var oldest = position - WindowSize;
            var found = 0;
            while (candidate >= 0 && candidate > oldest && chain-- > 0)
            {
                var other = data + candidate;
                if (other[best] == current[best] && *(uint*)other == first)
                {
                    var length = 4;
                    while (length + 8 <= limit && *(ulong*)(other + length) == *(ulong*)(current + length)) length += 8;
                    while (length < limit && other[length] == current[length]) length++;
                    if (length > best)
                    {
                        // 短い一致は、遠いとかえって大きくなる。
                        var gap = position - candidate;
                        if (length > 5 || gap <= (length == 4 ? 256 : 4096))
                        {
                            best = found = length;
                            distance = gap;
                            if (length >= NiceLength || length >= limit) break;
                        }
                    }
                }
                candidate = _chain[candidate & (WindowSize - 1)];
            }
            return found;
        }

        void AddLiteral(byte value)
        {
            _tokens[_tokenCount++] = value;
            _literals.Counts[value]++;
        }

        void AddMatch(int length, int distance)
        {
            _tokens[_tokenCount++] = 0x80000000u | (uint)(length - 3) << 16 | (uint)(distance - 1);
            _literals.Counts[257 + LengthSymbol[length - 3]]++;
            _distances.Counts[DistanceToSymbol(distance)]++;
        }

        // ---- ブロックの書き出し

        void WriteBlock(long end, bool last)
        {
            var raw = end - _blockStart;
            if (raw == 0 && !last) return;
            _literals.Counts[EndOfBlock]++;
            var literalCounts = (int[])_literals.Counts.Clone();
            var distanceCounts = (int[])_distances.Counts.Clone();
            _literals.Build();
            _distances.Build();
            var literalCodes = 286;
            while (literalCodes > 257 && _literals.Lengths[literalCodes - 1] == 0) literalCodes--;
            var distanceCodes = 30;
            while (distanceCodes > 1 && _distances.Lengths[distanceCodes - 1] == 0) distanceCodes--;
            var runs = CollectRuns(literalCodes, distanceCodes);
            var orderCount = 19;
            while (orderCount > 4 && _codeLengths.Lengths[LengthOrder[orderCount - 1]] == 0) orderCount--;

            long header = 14 + 3 * orderCount;
            for (var i = 0; i < runs; i++) header += _codeLengths.Lengths[_runs[i]] + RunExtraBits(_runs[i]);
            var dynamicBits = header + BodyBits(literalCounts, distanceCounts, _literals, _distances);
            var fixedBits = BodyBits(literalCounts, distanceCounts, _fixedLiterals, _fixedDistances);
            var storedBits = raw * 8 + (raw / 65535 + 1) * 40;

            if (storedBits < dynamicBits && storedBits < fixedBits)
            {
                WriteStored(end, last);
            }
            else if (fixedBits <= dynamicBits)
            {
                WriteBits((last ? 1u : 0u) | 1u << 1, 3);
                WriteTokens(_fixedLiterals, _fixedDistances);
            }
            else
            {
                WriteBits((last ? 1u : 0u) | 2u << 1, 3);
                WriteBits((uint)(literalCodes - 257), 5);
                WriteBits((uint)(distanceCodes - 1), 5);
                WriteBits((uint)(orderCount - 4), 4);
                for (var i = 0; i < orderCount; i++) WriteBits(_codeLengths.Lengths[LengthOrder[i]], 3);
                for (var i = 0; i < runs; i++)
                {
                    int symbol = _runs[i];
                    WriteBits(_codeLengths.Codes[symbol], _codeLengths.Lengths[symbol]);
                    if (symbol >= 16) WriteBits(_runExtra[i], RunExtraBits(symbol));
                }
                WriteTokens(_literals, _distances);
            }
            _blockStart = end;
            _tokenCount = 0;
            _literals.Reset();
            _distances.Reset();
        }

        static long BodyBits(int[] literalCounts, int[] distanceCounts, HuffmanCode literals, HuffmanCode distances)
        {
            long total = 0;
            for (var i = 0; i < literalCounts.Length; i++)
                total += (long)literalCounts[i] * (literals.Lengths[i] + (i > EndOfBlock ? LengthExtra[i - 257] : 0));
            for (var i = 0; i < distanceCounts.Length; i++)
                total += (long)distanceCounts[i] * (distances.Lengths[i] + DistanceExtra[i]);
            return total;
        }

        static int RunExtraBits(int symbol) => symbol == 16 ? 2 : symbol == 17 ? 3 : symbol == 18 ? 7 : 0;

        /// <summary>符号の長さの列を、繰り返しをまとめた形（0〜18）にする。戻り値は個数。</summary>
        int CollectRuns(int literalCodes, int distanceCodes)
        {
            var total = literalCodes + distanceCodes;
            _codeLengths.Reset();
            var count = 0;
            for (var i = 0; i < total;)
            {
                var value = LengthAt(i, literalCodes);
                var run = 1;
                while (i + run < total && LengthAt(i + run, literalCodes) == value) run++;
                i += run;
                if (value == 0)
                {
                    while (run >= 11)
                    {
                        var n = Math.Min(run, 138);
                        AddRun(ref count, 18, n - 11);
                        run -= n;
                    }
                    if (run >= 3)
                    {
                        AddRun(ref count, 17, run - 3);
                        run = 0;
                    }
                }
                else
                {
                    AddRun(ref count, value, 0);
                    run--;
                    while (run >= 3)
                    {
                        var n = Math.Min(run, 6);
                        AddRun(ref count, 16, n - 3);
                        run -= n;
                    }
                }
                for (; run > 0; run--) AddRun(ref count, value, 0);
            }
            _codeLengths.Build();
            return count;
        }

        int LengthAt(int i, int literalCodes) => i < literalCodes ? _literals.Lengths[i] : _distances.Lengths[i - literalCodes];

        void AddRun(ref int count, int symbol, int extra)
        {
            _runs[count] = (byte)symbol;
            _runExtra[count] = (byte)extra;
            _codeLengths.Counts[symbol]++;
            count++;
        }

        void WriteTokens(HuffmanCode literals, HuffmanCode distances)
        {
            var codes = literals.Codes;
            var lengths = literals.Lengths;
            for (var i = 0; i < _tokenCount; i++)
            {
                var token = _tokens[i];
                if (token < 256)
                {
                    WriteBits(codes[token], lengths[token]);
                    continue;
                }
                var length = (int)(token >> 16 & 255);
                var distance = (int)(token & 0x7FFF) + 1;
                int symbol = LengthSymbol[length];
                WriteBits(codes[257 + symbol], lengths[257 + symbol]);
                if (LengthExtra[symbol] > 0) WriteBits((uint)(length + 3 - LengthBase[symbol]), LengthExtra[symbol]);
                symbol = DistanceToSymbol(distance);
                WriteBits(distances.Codes[symbol], distances.Lengths[symbol]);
                if (DistanceExtra[symbol] > 0) WriteBits((uint)(distance - DistanceBase[symbol]), DistanceExtra[symbol]);
            }
            WriteBits(codes[EndOfBlock], lengths[EndOfBlock]);
        }

        void WriteStored(long end, bool last)
        {
            var position = _blockStart;
            do
            {
                var n = (int)Math.Min(65535, end - position);
                WriteBits(last && position + n == end ? 1u : 0u, 3);
                FlushToByte();
                WriteByte((byte)n);
                WriteByte((byte)(n >> 8));
                WriteByte((byte)~n);
                WriteByte((byte)(~n >> 8));
                Reserve(n);
                fixed (byte* target = _output)
                    for (var i = 0; i < n; i++) target[_position + i] = _data[position + i];
                _position += n;
                position += n;
            } while (position < end);
        }

        // ---- ビットの書き出し

        void WriteBits(uint value, int count)
        {
            _bits |= (ulong)value << _bitCount;
            _bitCount += count;
            if (_bitCount < 32) return;
            Reserve(4);
            _output[_position] = (byte)_bits;
            _output[_position + 1] = (byte)(_bits >> 8);
            _output[_position + 2] = (byte)(_bits >> 16);
            _output[_position + 3] = (byte)(_bits >> 24);
            _position += 4;
            _bits >>= 32;
            _bitCount -= 32;
        }

        void FlushToByte()
        {
            for (; _bitCount > 0; _bitCount -= 8)
            {
                WriteByte((byte)_bits);
                _bits >>= 8;
            }
            _bits = 0;
            _bitCount = 0;
        }

        void WriteByte(byte value)
        {
            Reserve(1);
            _output[_position++] = value;
        }

        void Reserve(int count)
        {
            if (_position + count <= _output.Length) return;
            Array.Resize(ref _output, Math.Max(_output.Length * 2, _position + count));
        }

        public void Dispose() => _memory.Dispose();
    }
}
