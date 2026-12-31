using System;

namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>出現回数からハフマン符号を作る（符号の長さに上限あり）。同じ入力なら必ず同じ符号になる。</summary>
    internal sealed class HuffmanCode
    {
        readonly int _maxLength;
        readonly long[] _sorted;
        readonly long[] _work;
        readonly int[] _lengthCounts = new int[64];

        /// <summary>記号ごとの出現回数。Buildの前に数える。</summary>
        public readonly int[] Counts;
        /// <summary>記号ごとの符号の長さ（0は使わない記号）。</summary>
        public readonly byte[] Lengths;
        /// <summary>記号ごとの符号（下位ビットから書く向きに直したもの）。</summary>
        public readonly ushort[] Codes;

        public HuffmanCode(int symbols, int maxLength)
        {
            _maxLength = maxLength;
            Counts = new int[symbols];
            Lengths = new byte[symbols];
            Codes = new ushort[symbols];
            _sorted = new long[symbols];
            _work = new long[symbols];
        }

        public void Reset() => Array.Clear(Counts, 0, Counts.Length);

        public void Build()
        {
            // 展開する側の実装によっては符号が1つだけだと受け付けないため、必ず2つ以上にする。
            var used = 0;
            for (var i = 0; i < Counts.Length; i++)
                if (Counts[i] > 0) used++;
            for (var i = 0; used < 2; i++)
            {
                if (Counts[i] > 0) continue;
                Counts[i] = 1;
                used++;
            }

            // 出現回数の少ない順（同じなら記号の順）に並べる。
            var n = 0;
            for (var i = 0; i < Counts.Length; i++)
                if (Counts[i] > 0) _sorted[n++] = (long)Counts[i] << 16 | (uint)i;
            Array.Sort(_sorted, 0, n);

            CountLengths(n);
            LimitLengths();

            Array.Clear(Lengths, 0, Lengths.Length);
            var next = 0;
            for (var length = _maxLength; length >= 1; length--)
                for (var i = 0; i < _lengthCounts[length]; i++)
                    Lengths[(int)(_sorted[next++] & 0xFFFF)] = (byte)length;
            AssignCodes();
        }

        /// <summary>決まっている長さから符号を作る（固定ハフマン用）。</summary>
        public void AssignCodes()
        {
            var counts = new int[_maxLength + 2];
            foreach (var length in Lengths) counts[length]++;
            counts[0] = 0;
            var next = new int[_maxLength + 2];
            var code = 0;
            for (var length = 1; length <= _maxLength; length++)
            {
                code = (code + counts[length - 1]) << 1;
                next[length] = code;
            }
            for (var i = 0; i < Lengths.Length; i++)
            {
                int length = Lengths[i];
                if (length == 0) continue;
                var value = next[length]++;
                var reversed = 0;
                for (var b = 0; b < length; b++) reversed |= (value >> b & 1) << (length - 1 - b);
                Codes[i] = (ushort)reversed;
            }
        }

        /// <summary>
        /// 小さい2つをまとめる操作を繰り返して、長さごとの符号の数を求める。
        /// 並べ替え済みの列と、まとめた節の列（作った順に大きくなる）の先頭どうしを比べるので、優先度つきキューは要らない。
        /// </summary>
        void CountLengths(int n)
        {
            var parents = new int[2 * n];
            int leaf = 0, node = 0;
            for (var made = 0; made < n - 1; made++)
            {
                long sum = 0;
                for (var pick = 0; pick < 2; pick++)
                {
                    if (leaf < n && (node >= made || _sorted[leaf] >> 16 <= _work[node]))
                    {
                        sum += _sorted[leaf] >> 16;
                        parents[leaf++] = made;
                    }
                    else
                    {
                        sum += _work[node];
                        parents[n + node++] = made;
                    }
                }
                _work[made] = sum;
            }
            // 根から順に深さを決める。
            Array.Clear(_lengthCounts, 0, _lengthCounts.Length);
            var depths = new int[n];
            for (var i = n - 3; i >= 0; i--) depths[i] = depths[parents[n + i]] + 1;
            for (var i = 0; i < n; i++) _lengthCounts[Math.Min(depths[parents[i]] + 1, _lengthCounts.Length - 1)]++;
        }

        /// <summary>上限より長い符号を上限に縮め、足りなくなった分を短い符号を延ばして補う。</summary>
        void LimitLengths()
        {
            for (var length = _maxLength + 1; length < _lengthCounts.Length; length++)
            {
                _lengthCounts[_maxLength] += _lengthCounts[length];
                _lengthCounts[length] = 0;
            }
            long total = 0;
            for (var length = 1; length <= _maxLength; length++) total += (long)_lengthCounts[length] << (_maxLength - length);
            while (total > 1L << _maxLength)
            {
                _lengthCounts[_maxLength]--;
                for (var length = _maxLength - 1; length > 0; length--)
                {
                    if (_lengthCounts[length] == 0) continue;
                    _lengthCounts[length]--;
                    _lengthCounts[length + 1] += 2;
                    break;
                }
                total--;
            }
        }
    }
}
