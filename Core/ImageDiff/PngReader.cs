using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>
    /// PNGを画素まで展開する。1チャンネル8bitまでの全種類（白黒・RGB・パレット・アルファ・透明色・インターレース）に対応する。
    /// UnityやSystem.Drawingの読み込みは、透明な画素の色が変わったり環境で結果が違ったりするため使わない。
    /// </summary>
    public static unsafe class PngReader
    {
        static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        /// <summary>
        /// 出力にも残すチャンク。画像の見え方（ガンマ・色空間）と解像度に関わるものだけを残し、
        /// 文字情報・日時・編集ソフトの情報は残さない。
        /// </summary>
        static readonly HashSet<string> KeptChunks = new HashSet<string>
            { "cHRM", "gAMA", "iCCP", "sBIT", "sRGB", "cICP", "mDCV", "cLLI", "pHYs" };

        /// <summary>先頭がPNGの印か。</summary>
        public static bool IsPng(byte[] data)
        {
            if (data == null || data.Length < Signature.Length) return false;
            for (var i = 0; i < Signature.Length; i++)
                if (data[i] != Signature[i]) return false;
            return true;
        }

        public static PngImage ReadFile(string path)
        {
            try
            {
                return Read(File.ReadAllBytes(path));
            }
            catch (IOException e)
            {
                throw new FpmException(FpmErrorCode.E06FileAccess, e.Message, e);
            }
            catch (UnauthorizedAccessException e)
            {
                throw new FpmException(FpmErrorCode.E06FileAccess, e.Message, e);
            }
        }

        /// <summary>画像の大きさだけを読む。PNGでなければnull。</summary>
        public static (int width, int height)? ReadSize(string path)
        {
            try
            {
                var head = new byte[24];
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var read = 0;
                    while (read < head.Length)
                    {
                        var n = stream.Read(head, read, head.Length - read);
                        if (n <= 0) return null;
                        read += n;
                    }
                }
                if (!IsPng(head) || Encoding.ASCII.GetString(head, 12, 4) != "IHDR") return null;
                return ((int)ReadUInt32(head, 16), (int)ReadUInt32(head, 20));
            }
            catch (IOException e)
            {
                throw new FpmException(FpmErrorCode.E06FileAccess, e.Message, e);
            }
        }

        /// <summary>展開する。扱えない形式や壊れたデータならPngException。</summary>
        public static PngImage Read(byte[] data)
        {
            if (!IsPng(data)) throw new PngException("not a PNG file", true);
            var header = default(Header);
            byte[] palette = null, transparency = null;
            var chunks = new List<PngChunk>();
            var body = new List<ArraySegment<byte>>();
            var position = Signature.Length;
            var first = true;
            while (true)
            {
                if (position + 8 > data.Length) throw new PngException("PNG is truncated");
                var length = ReadUInt32(data, position);
                var type = Encoding.ASCII.GetString(data, position + 4, 4);
                position += 8;
                if (length > (uint)(data.Length - position) || data.Length - position - (int)length < 4) throw new PngException("PNG is truncated: " + type);
                var size = (int)length;
                if (first != (type == "IHDR")) throw new PngException("IHDR is not the first chunk");
                first = false;
                if (type == "IEND") break;
                switch (type)
                {
                    case "IHDR":
                        header = ReadHeader(data, position, size);
                        break;
                    case "PLTE":
                        palette = Copy(data, position, size);
                        break;
                    case "tRNS":
                        transparency = Copy(data, position, size);
                        break;
                    case "IDAT":
                        if (size > 0) body.Add(new ArraySegment<byte>(data, position, size));
                        break;
                    case "acTL":
                        throw new PngException("animated PNG", true);
                    default:
                        if (KeptChunks.Contains(type) && body.Count == 0) chunks.Add(new PngChunk(type, Copy(data, position, size)));
                        break;
                }
                position += size + 4;
            }
            if (body.Count == 0) throw new PngException("PNG has no image data");
            if (header.ColorType == PngColorType.Palette && (palette == null || palette.Length < 3)) throw new PngException("PLTE is missing");

            var output = OutputType(header.ColorType, transparency != null);
            // sBITは色の種類ごとに形が違うので、種類が変わるときは残さない。
            if (output != header.ColorType) chunks.RemoveAll(c => c.Type == "sBIT");

            var image = new PngImage(header.Width, header.Height, output, chunks);
            try
            {
                Decode(header, palette, transparency, body, image);
                return image;
            }
            catch (InvalidDataException e)
            {
                image.Dispose();
                throw new PngException("PNG image data is corrupted: " + e.Message);
            }
            catch
            {
                image.Dispose();
                throw;
            }
        }

        struct Header
        {
            public int Width, Height, Depth;
            public PngColorType ColorType;
            public bool Interlaced;

            public int Channels => ColorType == PngColorType.Rgba ? 4 : ColorType == PngColorType.Rgb ? 3 : ColorType == PngColorType.GrayAlpha ? 2 : 1;
        }

        static Header ReadHeader(byte[] data, int position, int size)
        {
            if (size != 13) throw new PngException("IHDR is invalid");
            uint width = ReadUInt32(data, position), height = ReadUInt32(data, position + 4);
            if (width == 0 || height == 0) throw new PngException("PNG size is invalid");
            if (width > PngImage.MaxDimension || height > PngImage.MaxDimension || (long)width * height > PngImage.MaxPixels)
                throw new PngException($"PNG is too large ({width}x{height})", true);
            int depth = data[position + 8], color = data[position + 9];
            if (data[position + 10] != 0 || data[position + 11] != 0 || data[position + 12] > 1) throw new PngException("unknown PNG method", true);
            if (depth == 16) throw new PngException("16-bit PNG", true);
            var indexed = color == 0 || color == 3;
            if (color != 0 && color != 2 && color != 3 && color != 4 && color != 6) throw new PngException("PNG color type is invalid");
            if (depth != 8 && !(indexed && (depth == 1 || depth == 2 || depth == 4))) throw new PngException("PNG bit depth is invalid");
            return new Header { Width = (int)width, Height = (int)height, Depth = depth, ColorType = (PngColorType)color, Interlaced = data[position + 12] == 1 };
        }

        static PngColorType OutputType(PngColorType type, bool transparent)
        {
            switch (type)
            {
                case PngColorType.Gray: return transparent ? PngColorType.GrayAlpha : PngColorType.Gray;
                case PngColorType.Rgb: return transparent ? PngColorType.Rgba : PngColorType.Rgb;
                case PngColorType.Palette: return transparent ? PngColorType.Rgba : PngColorType.Rgb;
                default: return type;
            }
        }

        static readonly int[] PassX = { 0, 4, 0, 2, 0, 1, 0 }, PassY = { 0, 0, 4, 0, 2, 0, 1 };
        static readonly int[] PassStepX = { 8, 8, 4, 4, 2, 2, 1 }, PassStepY = { 8, 8, 8, 4, 4, 2, 2 };

        static void Decode(Header header, byte[] palette, byte[] transparency, List<ArraySegment<byte>> body, PngImage image)
        {
            var bits = header.Channels * header.Depth;
            var unit = Math.Max(1, bits / 8);
            var colors = BuildColors(header, palette, transparency);
            var key = TransparentColor(header, transparency);
            var longest = (int)(((long)header.Width * bits + 7) / 8);
            var current = new byte[longest + 1];
            var previous = new byte[longest + 1];
            using (var source = new SegmentStream(body))
            {
                // zlibのヘッダ（2バイト）を読み飛ばして、deflateの本体だけを渡す。
                var method = source.ReadByte();
                var flags = source.ReadByte();
                if (method < 0 || flags < 0 || (method & 15) != 8 || (method << 8 | flags) % 31 != 0 || (flags & 32) != 0)
                    throw new PngException("zlib header is invalid");
                using (var inflate = new DeflateStream(source, CompressionMode.Decompress, true))
                {
                    var passes = header.Interlaced ? 7 : 1;
                    for (var pass = 0; pass < passes; pass++)
                    {
                        int x0 = 0, y0 = 0, stepX = 1, stepY = 1;
                        if (header.Interlaced)
                        {
                            x0 = PassX[pass];
                            y0 = PassY[pass];
                            stepX = PassStepX[pass];
                            stepY = PassStepY[pass];
                        }
                        var width = (header.Width - x0 + stepX - 1) / stepX;
                        var height = (header.Height - y0 + stepY - 1) / stepY;
                        if (width <= 0 || height <= 0) continue;
                        var rowBytes = (int)(((long)width * bits + 7) / 8);
                        Array.Clear(previous, 0, previous.Length);
                        for (var row = 0; row < height; row++)
                        {
                            ReadExact(inflate, current, rowBytes + 1);
                            fixed (byte* line = current)
                            fixed (byte* above = previous)
                            {
                                Unfilter(line[0], line + 1, above + 1, rowBytes, unit);
                                var target = (uint*)image.Pixels + (long)(y0 + row * stepY) * header.Width + x0;
                                Expand(header, line + 1, width, target, stepX, colors, key);
                            }
                            var swap = previous;
                            previous = current;
                            current = swap;
                        }
                    }
                }
            }
        }

        static void ReadExact(Stream stream, byte[] buffer, int count)
        {
            var read = 0;
            while (read < count)
            {
                var n = stream.Read(buffer, read, count - read);
                if (n <= 0) throw new PngException("PNG image data is truncated");
                read += n;
            }
        }

        static void Unfilter(int filter, byte* line, byte* above, int count, int unit)
        {
            switch (filter)
            {
                case 0:
                    return;
                case 1:
                    for (var i = unit; i < count; i++) line[i] += line[i - unit];
                    return;
                case 2:
                    for (var i = 0; i < count; i++) line[i] += above[i];
                    return;
                case 3:
                    for (var i = 0; i < unit && i < count; i++) line[i] += (byte)(above[i] >> 1);
                    for (var i = unit; i < count; i++) line[i] += (byte)((line[i - unit] + above[i]) >> 1);
                    return;
                case 4:
                    for (var i = 0; i < unit && i < count; i++) line[i] += above[i];
                    for (var i = unit; i < count; i++) line[i] += (byte)Paeth(line[i - unit], above[i], above[i - unit]);
                    return;
                default:
                    throw new PngException("PNG filter type is invalid");
            }
        }

        internal static int Paeth(int left, int up, int corner)
        {
            int a = up - corner, b = left - corner, c = a + b;
            if (a < 0) a = -a;
            if (b < 0) b = -b;
            if (c < 0) c = -c;
            return a <= b && a <= c ? left : b <= c ? up : corner;
        }

        /// <summary>白黒とパレットは、値からRGBAを引く表にする。</summary>
        static uint[] BuildColors(Header header, byte[] palette, byte[] transparency)
        {
            if (header.ColorType == PngColorType.Palette)
            {
                var table = new uint[256];
                for (var i = 0; i < 256; i++)
                {
                    var has = i * 3 + 2 < palette.Length;
                    uint alpha = transparency != null && i < transparency.Length ? transparency[i] : 255u;
                    table[i] = has ? palette[i * 3] | (uint)palette[i * 3 + 1] << 8 | (uint)palette[i * 3 + 2] << 16 | alpha << 24 : alpha << 24;
                }
                return table;
            }
            if (header.ColorType == PngColorType.Gray)
            {
                var levels = 1 << header.Depth;
                var table = new uint[levels];
                for (var i = 0; i < levels; i++)
                {
                    var v = (uint)(i * 255 / (levels - 1));
                    table[i] = v * 0x010101u | 0xFF000000u;
                }
                if (transparency != null && transparency.Length >= 2)
                {
                    var key = transparency[0] << 8 | transparency[1];
                    if (key < levels) table[key] &= 0x00FFFFFFu;
                }
                return table;
            }
            return null;
        }

        /// <summary>RGBの透明色（なければnull）。</summary>
        static uint? TransparentColor(Header header, byte[] transparency)
        {
            if (header.ColorType != PngColorType.Rgb || transparency == null || transparency.Length < 6) return null;
            if (transparency[0] != 0 || transparency[2] != 0 || transparency[4] != 0) return null;
            return transparency[1] | (uint)transparency[3] << 8 | (uint)transparency[5] << 16;
        }

        static void Expand(Header header, byte* line, int width, uint* target, int step, uint[] colors, uint? key)
        {
            switch (header.ColorType)
            {
                case PngColorType.Rgba:
                    for (var x = 0; x < width; x++, target += step) *target = ((uint*)line)[x];
                    return;
                case PngColorType.Rgb:
                    for (var x = 0; x < width; x++, target += step, line += 3)
                    {
                        var color = line[0] | (uint)line[1] << 8 | (uint)line[2] << 16;
                        *target = color == key ? color : color | 0xFF000000u;
                    }
                    return;
                case PngColorType.GrayAlpha:
                    for (var x = 0; x < width; x++, target += step, line += 2) *target = line[0] * 0x010101u | (uint)line[1] << 24;
                    return;
                default:
                    var depth = header.Depth;
                    if (depth == 8)
                    {
                        for (var x = 0; x < width; x++, target += step) *target = colors[line[x]];
                        return;
                    }
                    var mask = (1 << depth) - 1;
                    for (var x = 0; x < width; x++, target += step)
                    {
                        var bit = x * depth;
                        *target = colors[line[bit >> 3] >> (8 - depth - (bit & 7)) & mask];
                    }
                    return;
            }
        }

        static uint ReadUInt32(byte[] data, int position) =>
            (uint)(data[position] << 24 | data[position + 1] << 16 | data[position + 2] << 8 | data[position + 3]);

        static byte[] Copy(byte[] data, int position, int size)
        {
            var result = new byte[size];
            Buffer.BlockCopy(data, position, result, 0, size);
            return result;
        }

        /// <summary>複数のIDATを1つにつなげて読むストリーム。</summary>
        sealed class SegmentStream : Stream
        {
            readonly List<ArraySegment<byte>> _segments;
            int _index;
            int _offset;

            public SegmentStream(List<ArraySegment<byte>> segments)
            {
                _segments = segments;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                var total = 0;
                while (count > 0 && _index < _segments.Count)
                {
                    var segment = _segments[_index];
                    var n = Math.Min(count, segment.Count - _offset);
                    Buffer.BlockCopy(segment.Array, segment.Offset + _offset, buffer, offset, n);
                    offset += n;
                    count -= n;
                    total += n;
                    _offset += n;
                    if (_offset != segment.Count) continue;
                    _index++;
                    _offset = 0;
                }
                return total;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
