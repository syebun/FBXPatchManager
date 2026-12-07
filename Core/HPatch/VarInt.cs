using System.IO;

namespace Syebun.FbxPatchManager.Core.HPatch
{
    /// <summary>
    /// HDiffPatchの可変長整数（hpatch_unpackUInt / hpatch_unpackUIntWithTag）。
    /// 上位ビットから7ビットずつ並び、各バイトの最上位ビットが「続きあり」を表す。
    /// タグ付きの場合は、先頭バイトの上位に tagBit 個のタグビットが入る。
    /// </summary>
    public static class VarInt
    {
        const int MaxBytes = 10;

        public static ulong Read(Stream s)
        {
            ulong value = 0;
            for (var i = 0; i < MaxBytes; i++)
            {
                var c = s.ReadByte();
                if (c < 0) throw Corrupted("unexpected end of stream in varint");
                value = Append(value, (byte)c, 7);
                if ((c & 0x80) == 0) return value;
            }
            throw Corrupted("varint too long");
        }

        public static ulong Read(byte[] buffer, ref int position, int end)
        {
            ulong value = 0;
            for (var i = 0; i < MaxBytes; i++)
            {
                if (position >= end) throw Corrupted("unexpected end of buffer in varint");
                var c = buffer[position++];
                value = Append(value, c, 7);
                if ((c & 0x80) == 0) return value;
            }
            throw Corrupted("varint too long");
        }

        /// <summary>先頭バイトの上位 tagBits ビットをタグとして読む可変長整数。</summary>
        public static ulong ReadWithTag(byte[] buffer, ref int position, int end, int tagBits, out uint tag)
        {
            if (tagBits < 0 || tagBits > 7) throw new System.ArgumentOutOfRangeException(nameof(tagBits));
            if (position >= end) throw Corrupted("unexpected end of buffer in tagged varint");
            var first = buffer[position++];
            tag = (uint)(first >> (8 - tagBits));
            var continueBit = 1 << (7 - tagBits);
            ulong value = (ulong)(first & (continueBit - 1));
            if ((first & continueBit) == 0) return value;
            for (var i = 1; i < MaxBytes; i++)
            {
                if (position >= end) throw Corrupted("unexpected end of buffer in tagged varint");
                var c = buffer[position++];
                value = Append(value, c, 7);
                if ((c & 0x80) == 0) return value;
            }
            throw Corrupted("tagged varint too long");
        }

        static ulong Append(ulong value, byte c, int bits)
        {
            if ((value >> (64 - bits)) != 0) throw Corrupted("varint overflow");
            return (value << bits) | (ulong)(byte)(c & 0x7F);
        }

        static FpmException Corrupted(string detail) => new FpmException(FpmErrorCode.E03DiffCorrupted, detail);
    }
}
