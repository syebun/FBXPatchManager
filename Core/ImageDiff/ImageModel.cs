using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>1つの帯（画像を横に分けた範囲）を符号化・復号する条件。</summary>
    internal unsafe struct BandArea
    {
        /// <summary>元の画像（RGBA 8bit）。全体が読める。</summary>
        public byte* Base;
        /// <summary>改変後の画像。符号化では読み、復号では書く。帯の外は読まない。</summary>
        public byte* Pixels;
        public int Width;
        public int Height;
        /// <summary>帯の最初の行と、終わりの次の行。最初の行はタイルの境目。</summary>
        public int FirstRow;
        public int EndRow;
        /// <summary>アルファが元の画像と同じ（送らない）。</summary>
        public bool AlphaSame;
        /// <summary>改変後の画像が白黒（R=G=B。Gだけ送る）。</summary>
        public bool Gray;
    }

    /// <summary>
    /// 元の画像を手がかりにして、改変後の画像を小さく表すモデル（可逆）。符号化と復号で同じ処理を通る。
    ///
    /// 1. 16×16画素のタイルごとに、変わった画素があるかを送る。変わっていないタイルは元の画像のまま。
    /// 2. 変わったタイルでは、画素ごとに次の順で送る。
    ///    a. 元の画像と同じか
    ///    b. 同じ色の画素が前に変わったときの色（対応表。両側で学習するので表は送らない）と同じか
    ///    c. どちらでもなければ、チャンネルごとに予測とのずれ
    /// 3. 予測は、近所の画素での「元→改変後」の変わり方から8通り作り、直近の誤差が小さいものを重くして混ぜる。
    /// 4. どのビットも、いくつもの文脈から求めた確率を混ぜて算術符号にする（MixingNetwork）。
    ///
    /// 配布済みの差分を読めなくなるので、処理の順番・定数・表の大きさを変えてはいけない（変えるときは形式の版を上げる）。
    /// 計算はすべて整数で行う。
    /// </summary>
    internal sealed unsafe class ImageModel : IDisposable
    {
        public const int TileSize = 16;

        const int SameInputs = 7, MappedInputs = 7, ResidualInputs = 14, Predictors = 8, ValueTables = 3;
        const int MapBits = 20, SameBits = 18, MappedBits = 16, ResidualBits = 14, ValueBits = 18;
        /// <summary>残差の1文脈あたりのスロット数（1つの判定木の節）。</summary>
        const int NodesPerContext = 32;
        const int DirectConfidence = 64, DirectLimit = 1023;
        const uint Half = 1u << 31;

        // 画素の結果（隣の画素の判定に使う）：bit0=元と同じ、bit1=対応表どおり、0=残差で送った。
        const byte ResultSame = 1, ResultMapped = 2, ResultResidual = 0;

        readonly BandArea _area;
        readonly int _stride;
        readonly int _errorStride;
        readonly int _tilesPerRow;
        readonly NativeBuffer _memory;
        readonly MixingNetwork _sameNet, _mappedNet, _residualNet;

        // 対応表：元の色 → 最後に変わったときの色と、直近の結果。
        readonly uint* _mapKey, _mapValue;
        readonly byte* _mapState;
        readonly uint* _sameSlots, _mappedSlots, _residualSlots, _sameDirect, _mappedDirect, _tileSlots, _lowBits;
        readonly ushort* _values;
        readonly byte* _tiles;
        readonly byte* _results;
        readonly ushort* _errors;
        readonly sbyte* _residuals;
        readonly byte* _signed, _magnitude;
        readonly uint* _errorWeight;
        readonly int* _rate;
        readonly uint** _slots;
        readonly uint** _buckets;
        readonly int* _predictions;
        readonly byte* _zero;

        BinaryCoder _coder;

        // いま処理している画素の周り（元の画像と改変後の画像）。
        byte* _a, _aw, _an, _anw, _ane, _aww, _ann;
        byte* _b, _bw, _bn, _bnw, _bne, _bww, _bnn;
        uint _color, _candidate;
        int _x, _y;
        bool _prepared;
        // Prepareの結果（近所での変わり方の大きさなど）。
        int _changeW, _changeN, _changeNE, _texture, _candidateChange, _candidateMiss, _candidateMissSum, _sameDelta, _history;

        /// <summary>終わったタイル数（変わったタイルだけを数える）。進み具合の表示に使う。</summary>
        public int DoneTiles;
        /// <summary>変わったタイルの数。タイルの一覧を読み終えるまでは-1。</summary>
        public int ChangedTiles = -1;
        /// <summary>残差で送った画素の数（帯に分けるかを決める目安）。</summary>
        public long ResidualPixels;

        public ImageModel(BandArea area)
        {
            _area = area;
            _stride = area.Width * 4;
            _errorStride = area.Width + 4;
            _tilesPerRow = (area.Width + TileSize - 1) / TileSize;
            var tileCount = (long)_tilesPerRow * TileRows(area.EndRow - area.FirstRow);

            long map = 1L << MapBits, same = SameInputs * (1L << SameBits), mapped = MappedInputs * (1L << MappedBits);
            long residual = ResidualInputs * (1L << ResidualBits) * NodesPerContext, values = ValueTables * (1L << ValueBits);
            long errors = 4L * 2 * Predictors * _errorStride, residuals = 4L * 2 * _errorStride, results = 3L * (area.Width + 8);
            const int levels = ModelTables.SymbolCenter * 2 + 1;
            _memory = new NativeBuffer((map * 2 + same + mapped + residual + 2048 + 4096 + 64 + 64 + 2048 + 1024) * 4 + map + values * 2 + errors * 2 + residuals +
                                       results + tileCount + levels * 2 + 64 * sizeof(uint*) + 256, false);
            var p = _memory.Pointer;
            byte* Take(long bytes)
            {
                var q = p;
                p += (bytes + 7) & ~7L;
                return q;
            }

            _slots = (uint**)Take(32 * sizeof(uint*));
            _buckets = (uint**)Take(32 * sizeof(uint*));
            _mapKey = (uint*)Take(map * 4);
            _mapValue = (uint*)Take(map * 4);
            _mapState = Take(map);
            _sameSlots = (uint*)Take(same * 4);
            _mappedSlots = (uint*)Take(mapped * 4);
            _residualSlots = (uint*)Take(residual * 4);
            _sameDirect = (uint*)Take(2048 * 4);
            _mappedDirect = (uint*)Take(4096 * 4);
            _tileSlots = (uint*)Take(64 * 4);
            _lowBits = (uint*)Take(64 * 4);
            _values = (ushort*)Take(values * 2);
            _errors = (ushort*)Take(errors * 2);
            _residuals = (sbyte*)Take(residuals);
            _results = Take(results);
            _tiles = Take(tileCount);
            _errorWeight = (uint*)Take(2048 * 4);
            _rate = (int*)Take(1024 * 4);
            _signed = Take(levels);
            _magnitude = Take(levels);
            _predictions = (int*)Take(Predictors * 4);
            _zero = Take(8);

            NativeBuffer.Fill(_mapState, map, 0);
            NativeBuffer.FillUInt32(_sameSlots, same, Half);
            NativeBuffer.FillUInt32(_mappedSlots, mapped, Half);
            NativeBuffer.FillUInt32(_residualSlots, residual, Half);
            NativeBuffer.FillUInt32(_sameDirect, 2048, Half);
            NativeBuffer.FillUInt32(_mappedDirect, 4096, Half);
            NativeBuffer.FillUInt32(_tileSlots, 64, Half);
            NativeBuffer.FillUInt32(_lowBits, 64, Half);
            NativeBuffer.Fill((byte*)_values, values * 2, 0);
            NativeBuffer.Fill((byte*)_errors, errors * 2, 0);
            NativeBuffer.Fill((byte*)_residuals, residuals, 0);
            NativeBuffer.Fill(_results, results, ResultSame);
            NativeBuffer.Fill(_tiles, tileCount, 0);
            NativeBuffer.Fill(_zero, 8, 0);
            for (var i = 0; i < 2048; i++) _errorWeight[i] = ModelTables.ErrorWeight[i];
            for (var i = 0; i < 1024; i++) _rate[i] = ModelTables.Rate[i];
            for (var i = 0; i < levels; i++)
            {
                _signed[i] = ModelTables.SignedLevel[i];
                _magnitude[i] = ModelTables.Magnitude[i];
            }

            _sameNet = new MixingNetwork(SameInputs, 16, 256, 256, 127, 3, 6553);
            _mappedNet = new MixingNetwork(MappedInputs, 256, 128, 64, 60, 8, 7864);
            _residualNet = new MixingNetwork(ResidualInputs, 4 * NodesPerContext, 1024 * NodesPerContext, 256 * NodesPerContext, 127, 10, 5242);
        }

        public static int TileRows(int rows) => (rows + TileSize - 1) / TileSize;

        /// <summary>帯を符号化して、書いた内容を返す。</summary>
        public byte[] Encode(CancellationToken token)
        {
            var coder = new BinaryCoder();
            FindChangedTiles();
            Run(coder, token);
            return coder.Finish();
        }

        /// <summary>帯を復号して、改変後の画像に書く。</summary>
        public void Decode(byte[] data, int offset, int length, CancellationToken token)
        {
            Run(new BinaryCoder(data, offset, length), token);
        }

        void FindChangedTiles()
        {
            for (var y = _area.FirstRow; y < _area.EndRow; y++)
            {
                var a = (uint*)(_area.Base + (long)y * _stride);
                var b = (uint*)(_area.Pixels + (long)y * _stride);
                var tiles = _tiles + (long)(y - _area.FirstRow) / TileSize * _tilesPerRow;
                for (var x = 0; x < _area.Width; x++)
                {
                    if (a[x] != b[x]) tiles[x / TileSize] = 1;
                }
            }
        }

        void Run(BinaryCoder coder, CancellationToken token)
        {
            _coder = coder;
            CodeTiles(TileRows(_area.EndRow - _area.FirstRow));
            if (ChangedTiles == 0 && !coder.IsDecoder) return;
            for (var y = _area.FirstRow; y < _area.EndRow; y++)
            {
                if (((y - _area.FirstRow) & 3) == 0) token.ThrowIfCancellationRequested();
                CodeRow(y);
            }
        }

        // ---- 1. タイル

        void CodeTiles(int rows)
        {
            var changed = 0;
            var w = _tilesPerRow;
            for (var y = 0; y < rows; y++)
            {
                for (var x = 0; x < w; x++)
                {
                    var t = _tiles + (long)y * w + x;
                    var context = (x > 0 ? t[-1] : 0) | (y > 0 ? t[-w] : 0) << 1 | (x > 0 && y > 0 ? t[-w - 1] : 0) << 2 |
                                  (y > 0 && x + 1 < w ? t[-w + 1] : 0) << 3 | (x > 1 ? t[-2] : 0) << 4 | (y > 1 ? t[-2 * w] : 0) << 5;
                    var slot = _tileSlots + context;
                    var bit = _coder.Code(*t, Clip((int)(*slot >> 16), 64));
                    Update(slot, bit, 250);
                    *t = (byte)bit;
                    changed += bit;
                }
            }
            ChangedTiles = changed;
        }

        // ---- 2. 画素

        void CodeRow(int y)
        {
            var width = _area.Width;
            var index = y - _area.FirstRow;
            var parity = index & 1;
            NativeBuffer.Fill((byte*)(_errors + (long)parity * 4 * Predictors * _errorStride), 4L * Predictors * _errorStride * 2, 0);
            NativeBuffer.Fill((byte*)(_residuals + (long)parity * 4 * _errorStride), 4L * _errorStride, 0);
            var resultRow = width + 8;
            var f0 = _results + (long)(index % 3) * resultRow + 4;
            var f1 = _results + (long)((index + 2) % 3) * resultRow + 4;
            var f2 = _results + (long)((index + 1) % 3) * resultRow + 4;
            NativeBuffer.Fill(f0 - 4, resultRow, ResultSame);

            var tiles = _tiles + (long)(index / TileSize) * _tilesPerRow;
            var a = (uint*)(_area.Base + (long)y * _stride);
            var b = (uint*)(_area.Pixels + (long)y * _stride);
            var decode = _coder.IsDecoder;
            _y = y;
            for (var x = 0; x < width; x++)
            {
                if (tiles[x / TileSize] == 0)
                {
                    if (decode)
                    {
                        var end = Math.Min(x + TileSize, width);
                        for (var i = x; i < end; i++) b[i] = a[i];
                    }
                    x |= TileSize - 1;
                    continue;
                }

                var color = a[x];
                var mapIndex = Hash(color, 1) >> (32 - MapBits);
                var state = _mapState[mapIndex];
                if (state != 0 && _mapKey[mapIndex] != color) state = 0;
                var candidate = (state & 0x80) != 0 ? _mapValue[mapIndex] : color;
                var differs = candidate != color ? 1 : 0;
                _x = x;
                _color = color;
                _candidate = candidate;
                _prepared = false;

                // a. 元の画像と同じか
                var same = b[x] == color ? 1 : 0;
                int fw = f0[x - 1], fn = f1[x], fnw = f1[x - 1], fne = f1[x + 1], fnn = f2[x], fww = f0[x - 2];
                var pattern = (fw & 1) | (fn & 1) << 1 | (fnw & 1) << 2 | (fne & 1) << 3 | (fnn & 1) << 4 | (fww & 1) << 5 |
                              (f2[x + 1] & 1) << 6 | (f2[x - 1] & 1) << 7 | (f1[x - 2] & 1) << 8 | (f1[x + 2] & 1) << 9;
                var direct = _sameDirect + pattern * 2 + differs;
                var p = (int)(*direct >> 16);
                // ほぼ決まっているときは、文脈を混ぜずにそのまま送る（速くするため）。
                same = (*direct & 1023) >= DirectConfidence && (p < 32 || p > 65504)
                    ? _coder.Code(same, Clip(p, 4))
                    : CodeSame(same, pattern, differs, f0 + x, f1 + x, f2 + x, state);
                Update(direct, same, DirectLimit);

                // 対応表の状態：bit7=変わったことがある、bit4-5=出てきた回数（3まで）、bit0-2=直近3回の結果（1=同じ）
                if (state != 0)
                {
                    var seen = state >> 4 & 3;
                    if (seen < 3) seen++;
                    _mapState[mapIndex] = (byte)((same != 0 ? state & 0x80 : 0x80) | seen << 4 | (state << 1 | same) & 7);
                }
                else
                {
                    _mapKey[mapIndex] = color;
                    _mapState[mapIndex] = (byte)((same != 0 ? 1 : 0x80) | 1 << 4);
                }
                if (same != 0)
                {
                    if (decode) b[x] = color;
                    f0[x] = ResultSame;
                    continue;
                }

                // b. 同じ色の画素が前に変わったときの色と同じか
                if (differs != 0)
                {
                    var hit = CodeMapped(b[x] == candidate ? 1 : 0, f0 + x, f1 + x, f2 + x, state);
                    if (hit != 0)
                    {
                        if (decode) b[x] = candidate;
                        f0[x] = ResultMapped;
                        continue;
                    }
                }

                // c. 予測とのずれ
                f0[x] = ResultResidual;
                CodeResidual(fw & 1);
                _mapValue[mapIndex] = b[x];
            }

            if ((index & (TileSize - 1)) == TileSize - 1 || y == _area.EndRow - 1)
            {
                var done = 0;
                for (var i = 0; i < _tilesPerRow; i++) done += tiles[i];
                Volatile.Write(ref DoneTiles, DoneTiles + done);
            }
        }

        int CodeSame(int bit, int pattern, int differs, byte* f0, byte* f1, byte* f2, int state)
        {
            Prepare(state);
            var same = f0[-3] & 1;
            for (var i = 1; i < 3; i++) same += f0[-i] & 1;
            for (var i = -3; i <= 3; i++) same += (f1[i] & 1) + (f2[i] & 1);
            int fw = f0[-1], fn = f1[0], fnw = f1[-1], fne = f1[1];
            int sw = fw & 1, sn = fn & 1;
            var a = (uint*)_a;
            var x = _x;
            var equal = (x > 0 && a[-1] == _color ? 1 : 0) | (_y > 0 && a[-_area.Width] == _color ? 2 : 0) |
                        (x + 1 < _area.Width && a[1] == _color ? 4 : 0) | (_y + 1 < _area.Height && a[_area.Width] == _color ? 8 : 0);
            const uint mask = (1u << SameBits) - 1;
            var slots = _slots;
            var table = _sameSlots;
            slots[0] = table + (same | differs << 5 | _history << 6 | _changeW << 11);
            table += 1 << SameBits;
            slots[1] = table + (Hash((uint)((fw + 3 * fn + 9 * fnw + 27 * fne) * 2 + differs), (uint)equal) & mask);
            table += 1 << SameBits;
            slots[2] = table + (Hash(_color, 77) & mask);
            table += 1 << SameBits;
            slots[3] = table + (_texture | sw << 12 | sn << 13 | differs << 14 | (fne & 1) << 15);
            table += 1 << SameBits;
            slots[4] = table + (Hash(*(uint*)_aw ^ Hash(*(uint*)_an, _color), (uint)differs) & mask);
            table += 1 << SameBits;
            slots[5] = table + (Hash(_color, (uint)((pattern & 15) | differs << 4 | _sameDelta << 5)) & mask);
            table += 1 << SameBits;
            slots[6] = table + (_history | differs << 5 | (sw + sn * 2) << 6 | _changeW << 8 | _changeN << 11 | (_sameDelta & 3) << 14);

            var near = sw + sn + (fnw & 1) + (fne & 1) + (f2[0] & 1) + (f0[-2] & 1);
            return _sameNet.Code(_coder, slots, near * 2 + differs, (_changeW * 8 + _changeN) * 2 + differs, pattern & 255, bit);
        }

        int CodeMapped(int bit, byte* f0, byte* f1, byte* f2, int state)
        {
            int fw = f0[-1], fn = f1[0], fnw = f1[-1], fne = f1[1], fnn = f2[0], fww = f0[-2];
            SetNeighbors();
            var delta = _candidate - _color;
            var up = _y > _area.FirstRow;
            var equalW = _x > 0 && *(uint*)_bw - *(uint*)_aw == delta ? 1 : 0;
            var equalN = up && *(uint*)_bn - *(uint*)_an == delta ? 1 : 0;
            var near = fw >> 1 | (fn >> 1) << 1;
            var direct = _mappedDirect + (near | (fnw >> 1) << 2 | (fne >> 1) << 3 | (fnn >> 1) << 4 | (fww >> 1) << 5 |
                                          ((state >> 4 & 3) == 3 ? 1 : 0) << 6 | ((state & 7) == 0 ? 1 : 0) << 7 | equalW << 8 | equalN << 9);
            var p = (int)(*direct >> 16);
            if ((*direct & 1023) >= DirectConfidence && (p < 32 || p > 65504))
            {
                bit = _coder.Code(bit, Clip(p, 4));
            }
            else
            {
                Prepare(state);
                const uint mask = (1u << MappedBits) - 1;
                var slots = _slots;
                var table = _mappedSlots;
                var missSum = _candidateMissSum > 15 ? 15 : _candidateMissSum;
                slots[0] = table + (fw + 3 * fn + 9 * fnw + 27 * fne + 81 * fnn + 243 * fww);
                table += 1 << MappedBits;
                slots[1] = table + (Hash(_color, 5) & mask);
                table += 1 << MappedBits;
                slots[2] = table + (_changeW | _changeN << 3 | _changeNE << 6 | _candidateChange << 9);
                table += 1 << MappedBits;
                slots[3] = table + (missSum | _candidateMiss << 4 | fw << 7 | fn << 9 | fne << 11);
                table += 1 << MappedBits;
                slots[4] = table + (Hash(_color, (uint)(fw * 3 + fn + _sameDelta * 16)) & mask);
                table += 1 << MappedBits;
                slots[5] = table + (Hash(Hash(delta, *(uint*)_bw - *(uint*)_aw), *(uint*)_bn - *(uint*)_an) & mask);
                table += 1 << MappedBits;
                slots[6] = table + (_texture | _candidateMiss << 12);
                bit = _mappedNet.Code(_coder, slots, (near + 4 * _candidateChange) * 8 + _candidateMiss, _changeW * 16 + _sameDelta, missSum * 4 + near, bit);
            }
            Update(direct, bit, DirectLimit);
            return bit;
        }

        /// <summary>隣の画素の位置を求める。画像や帯の端では、内側の近い画素で代わりにする。</summary>
        void SetNeighbors()
        {
            var x = _x;
            var up = _y > _area.FirstRow;
            var offset = (long)_y * _stride + x * 4;
            var stride = _stride;
            _a = _area.Base + offset;
            _b = _area.Pixels + offset;
            _aw = x > 0 ? _a - 4 : up ? _a - stride : _zero;
            _bw = x > 0 ? _b - 4 : up ? _b - stride : _zero;
            _an = up ? _a - stride : _aw;
            _bn = up ? _b - stride : _bw;
            _anw = x > 0 && up ? _a - stride - 4 : _an;
            _bnw = x > 0 && up ? _b - stride - 4 : _bn;
            _ane = up && x + 1 < _area.Width ? _a - stride + 4 : _an;
            _bne = up && x + 1 < _area.Width ? _b - stride + 4 : _bn;
        }

        /// <summary>近所の画素での変わり方の大きさと、元の画像の模様の細かさを求める（1画素に1回だけ）。</summary>
        void Prepare(int state)
        {
            if (_prepared) return;
            _prepared = true;
            SetNeighbors();
            var ae = _x + 1 < _area.Width ? _a + 4 : _a;
            var south = _y + 1 < _area.Height ? _a + _stride : _a;
            int changeW = 0, changeN = 0, changeNE = 0, gw = 0, gn = 0, ge = 0, gs = 0, candidateChange = 0, miss = 0, missSum = 0;
            var candidate = _candidate;
            var sameDelta = candidate != _color ? 15 : 0;
            for (var c = 0; c < 4; c++)
            {
                int o = _a[c], aw = _aw[c], an = _an[c];
                int dw = _bw[c] - aw, dn = _bn[c] - an, dne = _bne[c] - _ane[c], dnw = _bnw[c] - _anw[c];
                var value = (int)(candidate >> (8 * c) & 255);
                var dc = value - o;
                changeW = Math.Max(changeW, Abs(dw));
                changeN = Math.Max(changeN, Abs(dn));
                changeNE = Math.Max(changeNE, Abs(dne));
                gw = Math.Max(gw, Abs(o - aw));
                gn = Math.Max(gn, Abs(o - an));
                ge = Math.Max(ge, Abs(o - ae[c]));
                gs = Math.Max(gs, Abs(o - south[c]));
                candidateChange = Math.Max(candidateChange, Abs(dc));
                if (dw != dc) sameDelta &= ~1;
                if (dn != dc) sameDelta &= ~2;
                if (dne != dc) sameDelta &= ~4;
                if (dnw != dc) sameDelta &= ~8;
                var distance = Abs(ToByte(o + Median(dw, dn, dnw)) - value);
                miss = Math.Max(miss, distance);
                missSum += distance;
            }
            var level = _magnitude + ModelTables.SymbolCenter;
            _changeW = level[changeW];
            _changeN = level[changeN];
            _changeNE = level[changeNE];
            _texture = level[gw] | level[gn] << 3 | level[ge] << 6 | level[gs] << 9;
            _candidateChange = level[candidateChange];
            _candidateMiss = level[miss];
            _candidateMissSum = missSum;
            _sameDelta = sameDelta;
            _history = state != 0 ? (state & 7) | (state >> 4 & 3) << 3 : 31;
        }

        // ---- 3. 残差

        // 送る順番：アルファ、G、R、B。
        static int ChannelAt(int k) => k == 0 ? 3 : k == 1 ? 1 : k == 2 ? 0 : 2;

        void CodeResidual(int westSame)
        {
            ResidualPixels++;
            SetNeighbors();
            var x = _x;
            var up2 = _y > _area.FirstRow + 1;
            _aww = x > 1 ? _a - 8 : _aw;
            _bww = x > 1 ? _b - 8 : _bw;
            _ann = up2 ? _a - 2L * _stride : _an;
            _bnn = up2 ? _b - 2L * _stride : _bn;

            var decode = _coder.IsDecoder;
            var first = 0;
            if (_area.AlphaSame)
            {
                first = 1;
                if (decode) _b[3] = _a[3];
            }
            var last = _area.Gray ? 1 : 3;
            int unchanged = 1, previous = 0, beforePrevious = 0;
            for (var k = first; k <= last; k++)
            {
                var residual = CodeChannel(k, unchanged, previous, beforePrevious, westSame);
                beforePrevious = previous;
                previous = residual;
                var c = ChannelAt(k);
                if (_b[c] != _a[c]) unchanged = 0;
            }
            if (_area.Gray && decode) _b[0] = _b[2] = _b[1];
        }

        /// <summary>1チャンネルを送る。戻り値は予測とのずれ。</summary>
        int CodeChannel(int k, int unchanged, int previous, int beforePrevious, int westSame)
        {
            var c = ChannelAt(k);
            int o = _a[c], aw = _aw[c], an = _an[c], anw = _anw[c], ane = _ane[c], aww = _aww[c], ann = _ann[c];
            int bw = _bw[c], bn = _bn[c], bnw = _bnw[c], bne = _bne[c], bww = _bww[c], bnn = _bnn[c];
            int dw = bw - aw, dn = bn - an, dnw = bnw - anw, dne = bne - ane, dww = bww - aww, dnn = bnn - ann;

            // 予測（元の画素に近所の変化を足す、近所の「元→改変後」を1次式で合わせる、など）
            var prediction = _predictions;
            var spatial = Median(bw, bn, bnw);
            var additive = ToByte(o + Median(dw, dn, dnw));
            var affine = Affine(o, aw, an, anw, ane, aww, ann, bw, bn, bnw, bne, bww, bnn);
            var ratio = k > 1 ? Ratio(ChannelAt(k - 1), o, dw, dn, dnw, dne, dww, dnn) : additive;
            prediction[0] = additive;
            prediction[1] = affine;
            prediction[2] = ToByte(bw + (o - aw + (o - an)) / 2 + (bn - bw) / 2);
            prediction[3] = ratio;
            prediction[4] = ToByte(o + dw + dn - dnw);
            prediction[5] = ToByte(o + (2 * dw - dww + (2 * dn - dnn)) / 2);
            prediction[6] = ToByte((bw + bn) / 2 + (bne - bnw) / 4);
            prediction[7] = ToByte(o + (dw + dn + dnw + dne + 32) / 4 - 8);

            // 直近の誤差が小さい予測ほど重くして混ぜる（4bitの小数つき）
            var column = _x + 2;
            var parity = (_y - _area.FirstRow) & 1;
            var errors = _errors + (parity * 4 + k) * (long)Predictors * _errorStride + (long)column * Predictors;
            var above = _errors + ((1 - parity) * 4 + k) * (long)Predictors * _errorStride + (long)column * Predictors;
            ulong weightSum = 0, valueSum = 0;
            var smallest = int.MaxValue;
            for (var j = 0; j < Predictors; j++)
            {
                var e = errors[j - Predictors] * 2 + above[j] * 2 + above[j - Predictors] + above[j + Predictors] + errors[j - 2 * Predictors];
                if (e < smallest) smallest = e;
                var weight = _errorWeight[e];
                weightSum += weight;
                valueSum += (ulong)weight * (uint)prediction[j];
            }
            var blended = (int)((valueSum * 16 + weightSum / 2) / weightSum);
            var center = ToByte((blended + 8) >> 4);
            var fraction = ((blended + 8) & 15) >> 2;
            if (k > 1) center = ToByte(center + previous / 2);

            var noise = smallest == 0 ? 0 : smallest < 4 ? 1 : smallest < 8 ? 2 : smallest < 16 ? 3 : smallest < 32 ? 4 : smallest < 64 ? 5 : smallest < 128 ? 6 : 7;
            var residuals = _residuals + (long)parity * 4 * _errorStride + column * 4 + c;
            var residualsAbove = _residuals + (long)(1 - parity) * 4 * _errorStride + column * 4 + c;

            // 文脈（どれも「予測の中心からのずれ」で表す）
            var signed = _signed + ModelTables.SymbolCenter;
            var level = _magnitude + ModelTables.SymbolCenter;
            var coded = k > 1 ? _b[ChannelAt(k - 1)] : 0;
            var codedBase = k > 1 ? _a[ChannelAt(k - 1)] : 0;
            var candidate = (int)(_candidate >> (8 * c) & 255);
            var uk = (uint)k;

            var values = _values;
            var value0 = values + (Hash(_color, Hash(uk + 100, k > 1 ? (uint)(coded | (k > 2 ? _b[ChannelAt(k - 2)] << 8 : 0)) : 0)) >> (32 - ValueBits));
            values += 1 << ValueBits;
            var value1 = values + (Hash((uint)(o | (k > 1 ? coded << 8 | codedBase << 16 : 0)), uk + 200) >> (32 - ValueBits));
            values += 1 << ValueBits;
            var other = _a[ChannelAt(k == 3 ? 1 : k == 1 ? 2 : 3 - k)];
            var value2 = values + (Hash((uint)(o | other << 8), uk + 300 + (k > 1 ? (uint)(coded - codedBase + 256) * 4 : 0)) >> (32 - ValueBits));

            var buckets = _buckets;
            var table = _residualSlots;
            const long step = (1L << ResidualBits) * NodesPerContext;
            buckets[0] = Bucket(table, (uint)(((signed[spatial - center] * 15 + signed[additive - center]) * 4 + k) * 2 + (fraction >> 1)));
            table += step;
            buckets[1] = Bucket(table, (uint)(((signed[affine - center] * 15 + signed[candidate - center]) * 4 + k) * 8 + noise));
            table += step;
            buckets[2] = Bucket(table, Hash((uint)((previous & 255) | (beforePrevious & 255) << 8), uk));
            table += step;
            buckets[3] = Bucket(table, (uint)(((signed[residuals[-4]] * 15 + signed[residualsAbove[0]]) * 15 + signed[residualsAbove[4]]) * 4 + k));
            table += step;
            buckets[4] = Bucket(table, Hash((uint)(o | candidate << 8), uk + 16));
            table += step;
            buckets[5] = Bucket(table, Hash((uint)(o - center + 256) | (uint)unchanged << 9 | (uint)noise << 10, uk + 32));
            table += step;
            buckets[6] = Bucket(table, (uint)((signed[o - center] * 15 + signed[previous]) * 16 + k * 4 + unchanged * 2 + westSame));
            table += step;
            buckets[7] = Bucket(table, Hash(signed[spatial - center] | (uint)(affine - center + 256) << 4 | (uint)(ratio - center + 256) << 13, uk + 64));
            table += step;
            buckets[8] = Bucket(table, (uint)(((level[bw - bnw] * 8 + level[bn - bne]) * 8 + level[Abs(o - aw) + Abs(o - an)]) * 4 + k));
            table += step;
            buckets[9] = Bucket(table, Hash((uint)(center | (previous & 255) << 8), uk + 96));
            table += step;
            buckets[10] = Bucket(table, ValueContext(*value0, center, uk, 0));
            table += step;
            buckets[11] = Bucket(table, ValueContext(*value1, center, uk, 1));
            table += step;
            buckets[12] = Bucket(table, ValueContext(*value2, center, uk, 2));
            table += step;
            buckets[13] = Bucket(table, Hash(_color, Hash(uk, (uint)coded)));

            var set = ((noise * 4 + k) * 8 + level[previous]) * NodesPerContext;
            var correction = ((noise * 4 + k) * 4 + fraction) * NodesPerContext;
            var residual = CodeNumber(_b[c] - center, k * NodesPerContext, set, correction);
            var result = (center + residual) & 255;
            if (_coder.IsDecoder) _b[c] = (byte)result;

            residuals[0] = (sbyte)(residual > 127 ? 127 : residual < -128 ? -128 : residual);
            for (var j = 0; j < Predictors; j++) errors[j] = (ushort)Abs(prediction[j] - result);
            Remember(value0, result);
            Remember(value1, result);
            Remember(value2, result);
            return residual;
        }

        /// <summary>
        /// ずれ（-255〜255）を送る。0か、符号、桁数（1、2-3、4-7…）、上位2ビットまでは文脈を混ぜ、その下は桁ごとの確率で送る。
        /// </summary>
        int CodeNumber(int value, int set1, int set2, int correction)
        {
            if (CodeNode(0, set1, set2, correction, value != 0 ? 1 : 0) == 0) return 0;
            var negative = CodeNode(1, set1, set2, correction, value < 0 ? 1 : 0);
            var magnitude = Abs(value);
            var targetClass = 0;
            while (magnitude >> (targetClass + 1) != 0) targetClass++;
            var digits = 0;
            while (digits < 7 && CodeNode(2 + digits + negative * 7, set1, set2, correction, targetClass > digits ? 1 : 0) != 0) digits++;

            var result = 1;
            if (digits >= 1)
            {
                var high = CodeNode(15 + digits, set1, set2, correction, magnitude >> (digits - 1) & 1);
                result = 2 | high;
                if (digits >= 2)
                {
                    var bit = magnitude >> (digits - 2) & 1;
                    bit = digits < 6 ? CodeNode(23 + (digits - 2) * 2 + high, set1, set2, correction, bit) : _coder.Code(bit, 32768);
                    result = result * 2 | bit;
                    for (var i = digits - 3; i >= 0; i--)
                    {
                        var slot = _lowBits + digits * 8 + i;
                        bit = _coder.Code(magnitude >> i & 1, Clip((int)(*slot >> 16), 64));
                        Update(slot, bit, 250);
                        result = result * 2 | bit;
                    }
                }
            }
            return negative != 0 ? -result : result;
        }

        int CodeNode(int node, int set1, int set2, int correction, int bit)
        {
            var slots = _slots;
            var buckets = _buckets;
            for (var i = 0; i < ResidualInputs; i++) slots[i] = buckets[i] + node;
            return _residualNet.Code(_coder, slots, set1 + node, set2 + node, correction + node, bit);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static uint* Bucket(uint* table, uint context) =>
            table + ((context ^ context >> 16) & ((1u << ResidualBits) - 1)) * NodesPerContext;

        /// <summary>同じ文脈で前に出た値（下位8bit）と、続けて当たった回数（上位8bit）を文脈にする。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static uint ValueContext(uint entry, int center, uint k, uint table)
        {
            var hits = entry >> 8;
            if (hits > 7) hits = 7;
            return hits != 0
                ? Hash((uint)((int)(entry & 255) - center + 256) | hits << 9, k + 400 + table * 8)
                : Hash(k, table + 7000);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Remember(ushort* entry, int value)
        {
            int e = *entry, hits = e >> 8;
            if (hits != 0 && (e & 255) == value)
            {
                if (hits < 20) *entry = (ushort)(e + 256);
            }
            else
            {
                *entry = (ushort)((hits > 2 ? hits / 2 : 1) << 8 | value);
            }
        }

        /// <summary>近所の6画素（近いほど重い）の「元→改変後」に1次式を当てはめて、この画素の値を予測する。</summary>
        static int Affine(int o, int aw, int an, int anw, int ane, int aww, int ann, int bw, int bn, int bnw, int bne, int bww, int bnn)
        {
            var sumA = 2 * aw + 2 * an + anw + ane + aww + ann;
            var sumB = 2 * bw + 2 * bn + bnw + bne + bww + bnn;
            var sumAA = 2 * aw * aw + 2 * an * an + anw * anw + ane * ane + aww * aww + ann * ann;
            var sumAB = 2 * aw * bw + 2 * an * bn + anw * bnw + ane * bne + aww * bww + ann * bnn;
            var variance = 8 * sumAA - sumA * sumA + 64;
            var covariance = 8 * sumAB - sumA * sumB + 64;
            var slope = covariance * 256 / variance;
            if (slope < -512) slope = -512;
            if (slope > 1024) slope = 1024;
            return ToByte((sumB * 256 + slope * (8 * o - sumA) + 1024) >> 11);
        }

        /// <summary>直前に送ったチャンネルの変化量に、近所での2つのチャンネルの変化の比を掛けて予測する。</summary>
        int Ratio(int coded, int o, int dw, int dn, int dnw, int dne, int dww, int dnn)
        {
            int numerator = 4, denominator = 8;
            var t = _bw[coded] - _aw[coded];
            numerator += 2 * t * dw;
            denominator += 2 * t * t;
            t = _bn[coded] - _an[coded];
            numerator += 2 * t * dn;
            denominator += 2 * t * t;
            t = _bnw[coded] - _anw[coded];
            numerator += t * dnw;
            denominator += t * t;
            t = _bne[coded] - _ane[coded];
            numerator += t * dne;
            denominator += t * t;
            t = _bww[coded] - _aww[coded];
            numerator += t * dww;
            denominator += t * t;
            t = _bnn[coded] - _ann[coded];
            numerator += t * dnn;
            denominator += t * t;
            var v = numerator * (_b[coded] - _a[coded]) * 2 + denominator;
            var d = 2 * denominator;
            var delta = v >= 0 ? v / d : -((-v + d - 1) / d);
            return ToByte(o + (delta > 255 ? 255 : delta < -255 ? -255 : delta));
        }

        // ---- 共通

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static uint Hash(uint a, uint b)
        {
            var h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA6Bu;
            h ^= h >> 15;
            h *= 0xC2B2AE35u;
            return h ^ h >> 13;
        }

        /// <summary>スロット（確率22bit＋回数10bit）を、出た結果に近づける。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void Update(uint* slot, int bit, int limit)
        {
            var state = *slot;
            var count = (int)(state & 1023);
            var probability = (int)(state >> 10);
            probability += (int)((long)(((bit << 22) - probability) >> 3) * _rate[count] >> 13);
            *slot = (uint)probability << 10 | (uint)(count < limit ? count + 1 : count);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Clip(int p, int margin) => p < margin ? margin : p > 65536 - margin ? 65536 - margin : p;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Abs(int v) => v < 0 ? -v : v;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int ToByte(int v) => v < 0 ? 0 : v > 255 ? 255 : v;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Median(int a, int b, int c)
        {
            int max = a > b ? a : b, min = a > b ? b : a;
            return c >= max ? min : c <= min ? max : a + b - c;
        }

        public void Dispose()
        {
            _sameNet.Dispose();
            _mappedNet.Dispose();
            _residualNet.Dispose();
            _memory.Dispose();
        }
    }
}
