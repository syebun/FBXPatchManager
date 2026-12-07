using System.IO;
using System.Text;

namespace Syebun.FbxPatchManager.Core.HPatch
{
    /// <summary>
    /// HDIFFSF20（HDiffPatchの単一圧縮ストリーム形式）のヘッダ。
    /// 「型タグ&amp;圧縮方式名\0」のあとに可変長整数が6つ並び、その直後から差分本体が始まる。
    /// </summary>
    public sealed class HDiffSf20Header
    {
        public const string Tag = "HDIFFSF20";

        public string CompressType { get; private set; }
        public ulong NewDataSize { get; private set; }
        public ulong OldDataSize { get; private set; }
        public ulong CoverCount { get; private set; }
        public ulong StepMemSize { get; private set; }
        public ulong UncompressedSize { get; private set; }
        public ulong CompressedSize { get; private set; }
        /// <summary>差分本体の開始位置（ファイル先頭から）。</summary>
        public long DataOffset { get; private set; }

        /// <summary>差分本体のバイト数（圧縮されていればcompressedSize、なければuncompressedSize）。</summary>
        public ulong StoredDataSize => CompressedSize > 0 ? CompressedSize : UncompressedSize;

        public static HDiffSf20Header Read(Stream s)
        {
            s.Position = 0;
            var tag = ReadUntil(s, (byte)'&', 32);
            if (tag != Tag)
                throw new FpmException(FpmErrorCode.E07ManifestInvalid, "unsupported diff type: " + tag);

            var header = new HDiffSf20Header
            {
                CompressType = ReadUntil(s, 0, 64),
                NewDataSize = VarInt.Read(s),
                OldDataSize = VarInt.Read(s),
                CoverCount = VarInt.Read(s),
                StepMemSize = VarInt.Read(s),
                UncompressedSize = VarInt.Read(s),
                CompressedSize = VarInt.Read(s),
            };
            header.DataOffset = s.Position;

            if (header.CompressedSize > header.UncompressedSize)
                throw new FpmException(FpmErrorCode.E03DiffCorrupted, "compressedSize > uncompressedSize");
            if ((ulong)(s.Length - header.DataOffset) < header.StoredDataSize)
                throw new FpmException(FpmErrorCode.E03DiffCorrupted, "diff data is truncated");
            return header;
        }

        /// <summary>差分ファイルの型タグだけを読む（位置は呼び出し側で戻す）。</summary>
        public static string ReadTypeTag(Stream s)
        {
            s.Position = 0;
            return ReadUntil(s, (byte)'&', 32);
        }

        static string ReadUntil(Stream s, byte terminator, int maxLength)
        {
            var sb = new StringBuilder();
            for (var i = 0; i <= maxLength; i++)
            {
                var c = s.ReadByte();
                if (c < 0) throw new FpmException(FpmErrorCode.E03DiffCorrupted, "unexpected end of diff header");
                if (c == terminator) return sb.ToString();
                sb.Append((char)c);
            }
            throw new FpmException(FpmErrorCode.E07ManifestInvalid, "diff header is not HDiffPatch format");
        }
    }
}
