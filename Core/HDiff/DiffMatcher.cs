using System;
using System.Collections.Generic;
using System.Threading;

namespace Syebun.FbxPatchManager.Core.HDiff
{
    /// <summary>
    /// 新データの各区間に対応する旧データの区間（カバー）を探す。
    /// 旧データの16バイトごとの指紋をハッシュ表に入れ、新データを1バイトずつずらしながら一致を探す。
    /// 完全一致を見つけたら、bsdiffと同じ考え方で、一致が過半数を保つ限り前後へ広げる。
    /// 少し違うだけの区間（頂点座標の一部が変わったメッシュなど）は、差分値（RLE）として持つ方が小さくなるためである。
    /// </summary>
    public static class DiffMatcher
    {
        const int Seed = 16;
        /// <summary>広げるとき、最良の位置から不一致がこれだけ先行したら打ち切る。</summary>
        const int ExtendGiveUp = 256;
        /// <summary>これ以上の長さで一致する候補が見つかれば、残りの候補は調べない。</summary>
        const int GoodEnough = 4096;

        public static List<Cover> Find(byte[] oldData, byte[] newData, HDiffCreateOptions options, IProgress<float> progress, CancellationToken token)
        {
            var covers = new List<Cover>();
            if (oldData.Length < Seed || newData.Length < Seed) return covers;

            var index = new SeedIndex(oldData);
            var minMatch = Math.Max(Seed, options.MinMatch);
            long lastNewEnd = 0;
            long lastOldEnd = 0;
            var i = 0;
            var limit = newData.Length - Seed;
            var nextReport = 0;
            var misses = 0;

            while (i <= limit)
            {
                if (i >= nextReport)
                {
                    token.ThrowIfCancellationRequested();
                    progress?.Report((float)i / newData.Length);
                    nextReport = i + (1 << 20);
                }

                // 直前のカバーと同じずれ（対角線）で続いていれば、それを優先する。
                var bestOld = -1L;
                var bestBack = 0;
                var bestLen = 0;
                var diagonal = lastOldEnd + (i - lastNewEnd);
                if (diagonal >= 0 && diagonal + Seed <= oldData.Length)
                    Consider(oldData, newData, diagonal, i, lastNewEnd, ref bestOld, ref bestBack, ref bestLen);

                var chain = 0;
                for (var c = index.First(newData, i); c >= 0 && chain < options.MaxChain && bestLen < GoodEnough; c = index.Next(c), chain++)
                    Consider(oldData, newData, index.Position(c), i, lastNewEnd, ref bestOld, ref bestBack, ref bestLen);

                if (bestOld < 0 || bestBack + bestLen < minMatch)
                {
                    // 一致しない区間が続くときは、調べる間隔を少しずつ広げる（新しく足されたデータで時間をかけないため）。
                    misses++;
                    i += 1 + Math.Min(misses >> 6, 32);
                    continue;
                }
                misses = 0;

                // 完全一致の区間 [start, start+len) を、不一致を含めて前後へ広げる。
                var newStart = i - bestBack;
                var oldStart = bestOld - bestBack;
                var length = (long)bestBack + bestLen;

                var back = ExtendBackward(oldData, newData, oldStart, newStart, lastNewEnd);
                newStart -= back;
                oldStart -= back;
                length += back;

                var forward = ExtendForward(oldData, newData, oldStart + length, newStart + length);
                length += forward;

                covers.Add(new Cover(oldStart, newStart, length));
                lastNewEnd = newStart + length;
                lastOldEnd = oldStart + length;
                i = (int)lastNewEnd;
            }
            progress?.Report(1f);
            return covers;
        }

        /// <summary>旧データ o と新データ i が一致するか調べ、前後の完全一致の長さが今までより長ければ採る。</summary>
        static void Consider(byte[] oldData, byte[] newData, long o, int i, long lastNewEnd, ref long bestOld, ref int bestBack, ref int bestLen)
        {
            if (o == bestOld) return;
            var len = 0;
            var maxLen = (int)Math.Min(oldData.Length - o, newData.Length - i);
            while (len < maxLen && oldData[o + len] == newData[i + len]) len++;
            if (len < Seed) return;
            var back = 0;
            while (i - back - 1 >= lastNewEnd && o - back - 1 >= 0 && oldData[o - back - 1] == newData[i - back - 1]) back++;
            if (back + len <= bestBack + bestLen) return;
            bestOld = o;
            bestBack = back;
            bestLen = len;
        }

        /// <summary>前へ広げる長さ。「一致数×2 − 長さ」が最大になる位置まで。</summary>
        static long ExtendForward(byte[] oldData, byte[] newData, long o, long n)
        {
            long best = 0, bestScore = 0, score = 0;
            var max = Math.Min(oldData.Length - o, newData.Length - n);
            for (long k = 0; k < max; k++)
            {
                score += oldData[o + k] == newData[n + k] ? 1 : -1;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = k + 1;
                }
                else if (bestScore - score > ExtendGiveUp) break;
            }
            return best;
        }

        /// <summary>後ろへ広げる長さ（直前のカバーの終わりまで）。</summary>
        static int ExtendBackward(byte[] oldData, byte[] newData, long o, long n, long lastNewEnd)
        {
            int best = 0;
            long bestScore = 0, score = 0;
            var max = Math.Min(o, n - lastNewEnd);
            for (var k = 1; k <= max; k++)
            {
                score += oldData[o - k] == newData[n - k] ? 1 : -1;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = k;
                }
                else if (bestScore - score > ExtendGiveUp) break;
            }
            return best;
        }

        /// <summary>旧データの16バイトの指紋のハッシュ表（連鎖法）。大きなファイルは間引いて索引する。</summary>
        sealed class SeedIndex
        {
            const int MaxEntries = 1 << 24;
            readonly byte[] _data;
            readonly int _step;
            readonly int _bits;
            readonly int[] _head;
            readonly int[] _next;

            public SeedIndex(byte[] data)
            {
                _data = data;
                var positions = data.Length - Seed + 1;
                _step = Math.Max(1, (positions + MaxEntries - 1) / MaxEntries);
                var count = (positions + _step - 1) / _step;
                _bits = 16;
                while (_bits < 22 && (1 << _bits) < count) _bits++;
                _head = new int[1 << _bits];
                for (var k = 0; k < _head.Length; k++) _head[k] = -1;
                _next = new int[count];
                for (var e = 0; e < count; e++)
                {
                    var h = Hash(data, e * _step, _bits);
                    _next[e] = _head[h];
                    _head[h] = e;
                }
            }

            public int First(byte[] probe, int position) => _head[Hash(probe, position, _bits)];
            public int Next(int entry) => _next[entry];
            public long Position(int entry) => (long)entry * _step;

            static int Hash(byte[] d, int p, int bits)
            {
                var a = BitConverter.ToUInt64(d, p);
                var b = BitConverter.ToUInt64(d, p + 8);
                var h = a * 0x9E3779B97F4A7C15UL ^ (b + 0x632BE59BD9B4E019UL) * 0xC2B2AE3D27D4EB4FUL;
                return (int)(h >> (64 - bits));
            }
        }
    }
}
