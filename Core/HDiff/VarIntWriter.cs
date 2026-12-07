using System.Collections.Generic;

namespace Syebun.FbxPatchManager.Core.HDiff
{
    /// <summary>HDiffPatchの可変長整数の書き込み（VarIntの逆。hpatch_packUInt / packUIntWithTag 相当）。</summary>
    public static class VarIntWriter
    {
        public static void Write(List<byte> output, ulong value)
        {
            var groups = 1;
            for (var t = value >> 7; t != 0; t >>= 7) groups++;
            for (var i = groups - 1; i >= 0; i--)
            {
                var b = (byte)((value >> (7 * i)) & 0x7F);
                if (i > 0) b |= 0x80;
                output.Add(b);
            }
        }

        /// <summary>先頭バイトの最上位1ビットをタグ（符号）に使う可変長整数。</summary>
        public static void WriteWithTag(List<byte> output, ulong value, bool tag)
        {
            var tagBit = tag ? (byte)0x80 : (byte)0;
            if (value < 0x40)
            {
                output.Add((byte)(tagBit | value));
                return;
            }
            // 先頭バイトに6ビット、続くバイトに7ビットずつ。シフト量が64以上にならないよう回数で止める。
            var following = 1;
            while (6 + 7 * following < 64 && (value >> (6 + 7 * following)) != 0) following++;
            output.Add((byte)(tagBit | 0x40 | (byte)((value >> (7 * following)) & 0x3F)));
            for (var i = following - 1; i >= 0; i--)
            {
                var b = (byte)((value >> (7 * i)) & 0x7F);
                if (i > 0) b |= 0x80;
                output.Add(b);
            }
        }
    }
}
