namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>
    /// 画像差分のモデルが使う固定の表。符号化した側と復号する側で1つでも値が違うと復号できないため、
    /// 浮動小数点を使わず、整数の計算だけで作る（環境によって丸めが変わらない）。
    /// 配布済みの差分を読めなくなるので、値を変えてはいけない（変えるときは形式の版を上げる）。
    /// </summary>
    internal static class ModelTables
    {
        /// <summary>Squashの添字の中心（0に対応する位置）。</summary>
        public const int SquashCenter = 3072;
        public const int SymbolCenter = 512;

        /// <summary>対数オッズ（256が1.0、-3072〜3072）→ 確率（16bit）。</summary>
        public static readonly ushort[] Squash = BuildSquash();
        /// <summary>確率（12bit）→ 対数オッズ（-2047〜2047）。</summary>
        public static readonly short[] Stretch = BuildStretch();
        /// <summary>出現回数 → 確率の動かし方（回数が多いほどゆっくり）。</summary>
        public static readonly int[] Rate = BuildRate();
        /// <summary>予測の直近の誤差 → 重み（誤差の2乗に反比例）。</summary>
        public static readonly uint[] ErrorWeight = BuildErrorWeight();
        /// <summary>差（-512〜512）を符号つき15段に丸めた値。</summary>
        public static readonly byte[] SignedLevel = BuildLevel(true);
        /// <summary>差（-512〜512）の大きさを8段に丸めた値。</summary>
        public static readonly byte[] Magnitude = BuildLevel(false);

        static ushort[] BuildSquash()
        {
            var table = new ushort[SquashCenter * 2 + 1];
            const ulong one = 1UL << 24;
            var e = one; // e^(d/256) の24bit固定小数点
            for (var d = 0; d <= SquashCenter; d++)
            {
                var v = (uint)(((e << 16) + (e + one) / 2) / (e + one));
                if (v > 65520) v = 65520;
                table[SquashCenter + d] = (ushort)v;
                table[SquashCenter - d] = (ushort)(65536 - v);
                e = (e * 4210720 + (1UL << 21)) >> 22; // 4210720 / 2^22 ≒ e^(1/256)
            }
            return table;
        }

        static short[] BuildStretch()
        {
            var table = new short[4096];
            var d = -2047;
            for (var i = 0; i < table.Length; i++)
            {
                var target = i * 16 + 8;
                while (d < 2047 && Squash[SquashCenter + d] < target) d++;
                table[i] = (short)d;
            }
            return table;
        }

        static int[] BuildRate()
        {
            var table = new int[1024];
            for (var i = 0; i < table.Length; i++) table[i] = 655360 / (10 * i + 16);
            return table;
        }

        static uint[] BuildErrorWeight()
        {
            var table = new uint[2048];
            for (var i = 0; i < table.Length; i++)
            {
                long e = i + 1;
                table[i] = (uint)((1 << 24) / (e * e) + 1);
            }
            return table;
        }

        static byte[] BuildLevel(bool signed)
        {
            var table = new byte[SymbolCenter * 2 + 1];
            for (var a = 0; a <= SymbolCenter; a++)
            {
                var k = a <= 2 ? a : a <= 4 ? 3 : a <= 8 ? 4 : a <= 16 ? 5 : a <= 40 ? 6 : 7;
                table[SymbolCenter + a] = (byte)(signed ? 7 + k : k);
                table[SymbolCenter - a] = (byte)(signed ? 7 - k : k);
            }
            return table;
        }
    }
}
