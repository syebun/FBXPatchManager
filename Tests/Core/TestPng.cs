using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>テスト用のPNGを組み立てる。本ツールの読み書きの確認に使うため、その処理は使わずに作る。</summary>
    public static class TestPng
    {
        public const int Gray = 0, Rgb = 2, Palette = 3, GrayAlpha = 4, Rgba = 6;

        static readonly int[] PassX = { 0, 4, 0, 2, 0, 1, 0 }, PassY = { 0, 0, 4, 0, 2, 0, 1 };
        static readonly int[] StepX = { 8, 8, 4, 4, 2, 2, 1 }, StepY = { 8, 8, 8, 4, 4, 2, 2 };

        public static int Channels(int colorType) => colorType == Rgba ? 4 : colorType == Rgb ? 3 : colorType == GrayAlpha ? 2 : 1;

        /// <param name="sample">(x, y, チャンネル) → 値。</param>
        /// <param name="chunks">IDATの前に入れるチャンク（PLTEやtRNSも含む）。</param>
        public static byte[] Encode(int width, int height, int colorType, int depth, Func<int, int, int, int> sample, bool interlaced = false,
            CompressionLevel level = CompressionLevel.Fastest, params (string type, byte[] data)[] chunks)
        {
            var body = new MemoryStream();
            for (var pass = 0; pass < (interlaced ? 7 : 1); pass++)
            {
                int x0 = interlaced ? PassX[pass] : 0, y0 = interlaced ? PassY[pass] : 0;
                int sx = interlaced ? StepX[pass] : 1, sy = interlaced ? StepY[pass] : 1;
                if (x0 >= width || y0 >= height) continue;
                byte[] previous = null;
                for (var y = y0; y < height; y += sy)
                {
                    var row = Pack(width, x0, sx, y, colorType, depth, sample);
                    // 行ごとにフィルターの種類を変えて、すべての種類を通す。
                    var filter = level == CompressionLevel.NoCompression ? 0 : (y / sy) % 5;
                    body.WriteByte((byte)filter);
                    var unit = Math.Max(1, Channels(colorType) * depth / 8);
                    for (var i = 0; i < row.Length; i++)
                    {
                        int a = i >= unit ? row[i - unit] : 0, b = previous?[i] ?? 0, c = i >= unit && previous != null ? previous[i - unit] : 0;
                        var p = filter == 0 ? 0 : filter == 1 ? a : filter == 2 ? b : filter == 3 ? (a + b) / 2 : Paeth(a, b, c);
                        body.WriteByte((byte)(row[i] - p));
                    }
                    previous = row;
                }
            }

            var raw = body.ToArray();
            var zlib = new MemoryStream();
            zlib.WriteByte(0x78);
            zlib.WriteByte(0x01);
            using (var deflate = new DeflateStream(zlib, level, true)) deflate.Write(raw, 0, raw.Length);
            uint s1 = 1, s2 = 0;
            foreach (var v in raw)
            {
                s1 = (s1 + v) % 65521;
                s2 = (s2 + s1) % 65521;
            }
            zlib.Write(BigEndian(s2 << 16 | s1), 0, 4);

            var output = new MemoryStream();
            output.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
            var header = new byte[13];
            BigEndian((uint)width).CopyTo(header, 0);
            BigEndian((uint)height).CopyTo(header, 4);
            header[8] = (byte)depth;
            header[9] = (byte)colorType;
            header[12] = (byte)(interlaced ? 1 : 0);
            Write(output, "IHDR", header);
            foreach (var (type, data) in chunks) Write(output, type, data);
            // IDATを2つに分ける（つなげて読む処理を通すため）。
            var all = zlib.ToArray();
            var half = all.Length / 2;
            Write(output, "IDAT", Slice(all, 0, half));
            Write(output, "IDAT", Slice(all, half, all.Length - half));
            Write(output, "IEND", new byte[0]);
            return output.ToArray();
        }

        static int Paeth(int a, int b, int c)
        {
            int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }

        static byte[] Pack(int width, int x0, int step, int y, int colorType, int depth, Func<int, int, int, int> sample)
        {
            var channels = Channels(colorType);
            var count = (width - x0 + step - 1) / step;
            var row = new byte[(count * channels * depth + 7) / 8];
            for (var i = 0; i < count; i++)
                for (var c = 0; c < channels; c++)
                {
                    var v = sample(x0 + i * step, y, c);
                    var k = i * channels + c;
                    if (depth == 16)
                    {
                        row[k * 2] = (byte)(v >> 8);
                        row[k * 2 + 1] = (byte)v;
                    }
                    else if (depth == 8) row[k] = (byte)v;
                    else row[k * depth / 8] |= (byte)((v & ((1 << depth) - 1)) << (8 - depth - k * depth % 8));
                }
            return row;
        }

        static void Write(Stream output, string type, byte[] data)
        {
            var body = new byte[data.Length + 4];
            Encoding.ASCII.GetBytes(type).CopyTo(body, 0);
            data.CopyTo(body, 4);
            output.Write(BigEndian((uint)data.Length), 0, 4);
            output.Write(body, 0, body.Length);
            var crc = uint.MaxValue;
            foreach (var v in body)
            {
                crc ^= v;
                for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320u : crc >> 1;
            }
            output.Write(BigEndian(~crc), 0, 4);
        }

        static byte[] BigEndian(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };

        static byte[] Slice(byte[] data, int start, int count)
        {
            var result = new byte[count];
            Buffer.BlockCopy(data, start, result, 0, count);
            return result;
        }
    }
}
