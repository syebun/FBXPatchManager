using System;

namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>
    /// 複数の文脈が出した「1である確率」を混ぜて1つの確率にし、結果に合わせて学習する（ロジスティックミキシング）。
    /// 重みの組を2種類（それぞれ別の見出しで選ぶ）持って平均し、最後に補正表（APM）を通す。
    /// 確率の入れ物（スロット）は32bitで、上位22bitが確率、下位10bitが出現回数。
    /// </summary>
    internal sealed unsafe class MixingNetwork : IDisposable
    {
        const int CorrectionSteps = 33;
        const int LogitRange = ModelTables.SquashCenter - 1;

        readonly int _inputs;
        readonly int _limit;
        readonly int _learningRate;
        readonly NativeBuffer _memory;
        readonly int* _weights1;
        readonly int* _weights2;
        readonly ushort* _correction;
        readonly int* _logits;
        readonly ushort* _squash;
        readonly short* _stretch;
        readonly int* _rate;

        /// <param name="inputs">文脈の数。このほかに定数の入力が1つ付く。</param>
        /// <param name="sets1">1つ目の重みの組の数。</param>
        /// <param name="sets2">2つ目の重みの組の数。</param>
        /// <param name="correctionSets">補正表の数。</param>
        /// <param name="limit">出現回数の上限（大きいほど、ゆっくり確実に学習する）。</param>
        /// <param name="learningRate">重みの学習の速さ。</param>
        /// <param name="initialWeight">重みの初期値（65536が1.0）。</param>
        public MixingNetwork(int inputs, int sets1, int sets2, int correctionSets, int limit, int learningRate, int initialWeight)
        {
            _inputs = inputs;
            _limit = limit;
            _learningRate = learningRate;
            long weightCount1 = (long)(inputs + 1) * sets1, weightCount2 = (long)(inputs + 1) * sets2;
            long correctionCount = (long)CorrectionSteps * correctionSets;
            const int squashLength = ModelTables.SquashCenter * 2 + 1;
            _memory = new NativeBuffer((weightCount1 + weightCount2 + inputs + 1 + 1024) * sizeof(int) + (correctionCount + 1) / 2 * 2 * sizeof(ushort) +
                                       (4096 + squashLength + 1) * sizeof(short), false);
            _weights1 = (int*)_memory.Pointer;
            _weights2 = _weights1 + weightCount1;
            _logits = _weights2 + weightCount2;
            _rate = _logits + inputs + 1;
            _correction = (ushort*)(_rate + 1024);
            _stretch = (short*)(_correction + (correctionCount + 1) / 2 * 2);
            _squash = (ushort*)(_stretch + 4096);

            NativeBuffer.FillUInt32((uint*)_weights1, weightCount1 + weightCount2, (uint)initialWeight);
            for (var i = 0; i < 1024; i++) _rate[i] = ModelTables.Rate[i];
            for (var i = 0; i < 4096; i++) _stretch[i] = ModelTables.Stretch[i];
            for (var i = 0; i < squashLength; i++) _squash[i] = ModelTables.Squash[i];
            for (var set = 0; set < correctionSets; set++)
                for (var j = 0; j < CorrectionSteps; j++)
                    _correction[set * CorrectionSteps + j] = _squash[j * 192];
        }

        /// <summary>1ビットを符号化または復号する。slotsは文脈ごとのスロット。</summary>
        public int Code(BinaryCoder coder, uint** slots, int set1, int set2, int correctionSet, int bit)
        {
            var n = _inputs;
            var logits = _logits;
            var stretch = _stretch;
            var squash = _squash;
            var w1 = _weights1 + set1 * (n + 1);
            var w2 = _weights2 + set2 * (n + 1);
            long sum1 = (long)w1[n] * 256, sum2 = (long)w2[n] * 256;
            for (var i = 0; i < n; i++)
            {
                int v = stretch[*slots[i] >> 20];
                logits[i] = v;
                sum1 += (long)w1[i] * v;
                sum2 += (long)w2[i] * v;
            }

            var logit1 = Clamp((int)(sum1 >> 16));
            var logit2 = Clamp((int)(sum2 >> 16));
            var logit = (logit1 + logit2) >> 1;
            var position = (logit + ModelTables.SquashCenter) * 32;
            var index = position / 6144;
            var fraction = position - index * 6144;
            var correction = _correction + correctionSet * CorrectionSteps + index;
            var corrected = (correction[0] * (6144 - fraction) + correction[1] * fraction) / 6144;
            var p = (squash[logit + ModelTables.SquashCenter] + corrected + 1) >> 1;
            if (p < 16) p = 16;
            else if (p > 65520) p = 65520;

            bit = coder.Code(bit, p);

            if (fraction > 3072) correction++;
            *correction = (ushort)(*correction + (((bit != 0 ? 65535 : 0) - *correction) >> 7));

            var target = bit << 16;
            var error1 = ((target - squash[logit1 + ModelTables.SquashCenter]) >> 4) * _learningRate;
            var error2 = ((target - squash[logit2 + ModelTables.SquashCenter]) >> 4) * _learningRate;
            var goal = bit << 22;
            var rate = _rate;
            var limit = _limit;
            for (var i = 0; i < n; i++)
            {
                var v = logits[i];
                w1[i] += (v * error1 + 0x2000) >> 14;
                w2[i] += (v * error2 + 0x2000) >> 14;
                var slot = slots[i];
                var state = *slot;
                var count = (int)(state & 1023);
                var probability = (int)(state >> 10);
                probability += (int)((long)((goal - probability) >> 3) * rate[count] >> 13);
                *slot = (uint)probability << 10 | (uint)(count < limit ? count + 1 : count);
            }
            w1[n] += (256 * error1 + 0x2000) >> 14;
            w2[n] += (256 * error2 + 0x2000) >> 14;
            return bit;
        }

        static int Clamp(int v) => v > LogitRange ? LogitRange : v < -LogitRange ? -LogitRange : v;

        public void Dispose() => _memory.Dispose();
    }
}
