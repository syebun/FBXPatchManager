using System;
using System.IO;
using System.Text;
using System.Threading;

namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>
    /// PNGの書き出し。画素と残すチャンクが同じなら、どの環境でも同じバイト列になる。
    /// 画像専用の差分では、改変ファイルそのものではなく、この書き出しの結果を出力ファイルとする。
    /// マニフェストに入れた出力のハッシュは、この動きが変わらないことを前提にしているので、
    /// 圧縮やフィルターの選び方を変えるときは版（CurrentVersion）を上げ、これまでの版の動きも残すこと。
    /// </summary>
    public static unsafe class PngWriter
    {
        /// <summary>書き出しの動きの版。差分のヘッダとパッチプロジェクトに記録する。</summary>
        public const int CurrentVersion = 1;

        /// <summary>1つの区切り（1つのIDAT）に入れるデータの目安。区切りごとに別スレッドで圧縮する。</summary>
        const int SegmentBytes = 1 << 20;

        static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        public static bool Supports(int version) => version == CurrentVersion;

        public static void WriteFile(PngImage image, string path, int version = CurrentVersion, IProgress<float> progress = null, CancellationToken token = default)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                    Write(image, stream, version, progress, token);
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

        public static void Write(PngImage image, Stream output, int version = CurrentVersion, IProgress<float> progress = null, CancellationToken token = default)
        {
            if (!Supports(version)) throw new FpmException(FpmErrorCode.E05ToolTooOld, "unknown PNG writer version: " + version);
            var channels = Channels(image.ColorType);
            var stride = (long)image.Width * channels + 1;
            var rowsPerSegment = (int)((SegmentBytes + stride - 1) / stride);
            var segments = (image.Height + rowsPerSegment - 1) / rowsPerSegment;
            var compressed = new ArraySegment<byte>[segments];
            var checks = new uint[segments];
            var crcs = new uint[segments];
            var done = 0;
            // 先頭にはIDATの長さと種類（8バイト）を空けておく。最初の区切りにはzlibのヘッダも入れる。
            ParallelWork.Run(segments, i =>
            {
                token.ThrowIfCancellationRequested();
                var first = i * rowsPerSegment;
                var end = Math.Min(image.Height, first + rowsPerSegment);
                var reserve = i == 0 ? 10 : 8;
                compressed[i] = CompressRows(image, channels, first, end, reserve, out checks[i]);
                var data = compressed[i].Array;
                data[4] = (byte)'I';
                data[5] = (byte)'D';
                data[6] = (byte)'A';
                data[7] = (byte)'T';
                if (i == 0)
                {
                    data[8] = 0x78;
                    data[9] = 0x9C;
                }
                crcs[i] = Checksums.Crc32(data, 4, compressed[i].Count - 4);
                Interlocked.Increment(ref done);
            }, progress == null ? (Action)null : () => progress.Report((float)Volatile.Read(ref done) / segments), token);

            output.Write(Signature, 0, Signature.Length);
            var header = new byte[13];
            PutUInt32(header, 0, (uint)image.Width);
            PutUInt32(header, 4, (uint)image.Height);
            header[8] = 8;
            header[9] = (byte)image.ColorType;
            WriteChunk(output, "IHDR", header);
            foreach (var chunk in image.Chunks) WriteChunk(output, chunk.Type, chunk.Data);

            uint adler = 1;
            var tail = new byte[8];
            for (var i = 0; i < segments; i++)
            {
                var rows = Math.Min(image.Height, (i + 1) * rowsPerSegment) - i * rowsPerSegment;
                adler = Checksums.CombineAdler32(adler, checks[i], rows * stride);
                var data = compressed[i].Array;
                var size = compressed[i].Count;
                var crc = crcs[i];
                if (i == segments - 1)
                {
                    PutUInt32(tail, 0, adler);
                    crc = Checksums.Crc32(tail, 0, 4, crc);
                    PutUInt32(data, 0, (uint)(size - 8 + 4));
                    output.Write(data, 0, size);
                    output.Write(tail, 0, 4);
                }
                else
                {
                    PutUInt32(data, 0, (uint)(size - 8));
                    output.Write(data, 0, size);
                }
                PutUInt32(tail, 0, crc);
                output.Write(tail, 0, 4);
                compressed[i] = default;
            }
            WriteChunk(output, "IEND", Array.Empty<byte>());
            progress?.Report(1f);
        }

        internal static int Channels(PngColorType type) =>
            type == PngColorType.Rgba ? 4 : type == PngColorType.Rgb ? 3 : type == PngColorType.GrayAlpha ? 2 : 1;

        /// <summary>行の範囲をフィルターに通して圧縮する。直前の32KB分の行も作り直し、一致を探す辞書に使う。</summary>
        static ArraySegment<byte> CompressRows(PngImage image, int channels, int first, int end, int reserve, out uint adler)
        {
            var count = image.Width * channels;
            var stride = (long)count + 1;
            var window = (int)Math.Min(first, (DeflateEncoder.WindowSize + stride - 1) / stride);
            using (var filtered = new NativeBuffer((end - first + window) * stride, false))
            using (var rows = new NativeBuffer(2L * count + 16, true))
            using (var encoder = new DeflateEncoder())
            {
                var current = rows.Pointer;
                var above = current + count;
                if (first > window) Pack(image, channels, first - window - 1, above);
                var target = filtered.Pointer;
                for (var y = first - window; y < end; y++)
                {
                    Pack(image, channels, y, current);
                    Filter(current, above, count, channels, target);
                    target += stride;
                    var swap = current;
                    current = above;
                    above = swap;
                }
                var start = window * stride;
                adler = Checksums.Adler32(filtered.Pointer + start, filtered.Length - start);
                return encoder.Compress(filtered.Pointer, start, filtered.Length, end == image.Height, reserve);
            }
        }

        /// <summary>RGBAの1行を、書き出す色の種類の並びにする。</summary>
        static void Pack(PngImage image, int channels, int y, byte* target)
        {
            var width = image.Width;
            var source = image.Pixels + (long)y * width * 4;
            switch (channels)
            {
                case 4:
                    for (var x = 0; x < width; x++) ((uint*)target)[x] = ((uint*)source)[x];
                    return;
                case 3:
                    for (var x = 0; x < width; x++, source += 4, target += 3)
                    {
                        target[0] = source[0];
                        target[1] = source[1];
                        target[2] = source[2];
                    }
                    return;
                case 2:
                    for (var x = 0; x < width; x++, source += 4, target += 2)
                    {
                        target[0] = source[1];
                        target[1] = source[3];
                    }
                    return;
                default:
                    for (var x = 0; x < width; x++, source += 4) target[x] = source[1];
                    return;
            }
        }

        /// <summary>5種類のフィルターのうち、結果の絶対値の合計が最小のもの（同じなら番号の小さいもの）を使う。</summary>
        static void Filter(byte* row, byte* above, int count, int unit, byte* target)
        {
            long none = 0, sub = 0, up = 0, average = 0, paeth = 0;
            for (var i = 0; i < unit; i++)
            {
                int v = row[i], b = above[i];
                none += Magnitude(v);
                sub += Magnitude(v);
                up += Magnitude(v - b);
                average += Magnitude(v - (b >> 1));
                paeth += Magnitude(v - b);
            }
            for (var i = unit; i < count; i++)
            {
                int v = row[i], a = row[i - unit], b = above[i], c = above[i - unit];
                none += Magnitude(v);
                sub += Magnitude(v - a);
                up += Magnitude(v - b);
                average += Magnitude(v - ((a + b) >> 1));
                paeth += Magnitude(v - PngReader.Paeth(a, b, c));
            }
            var best = none;
            var filter = 0;
            if (sub < best)
            {
                best = sub;
                filter = 1;
            }
            if (up < best)
            {
                best = up;
                filter = 2;
            }
            if (average < best)
            {
                best = average;
                filter = 3;
            }
            if (paeth < best) filter = 4;

            *target++ = (byte)filter;
            switch (filter)
            {
                case 0:
                    for (var i = 0; i < count; i++) target[i] = row[i];
                    return;
                case 1:
                    for (var i = 0; i < unit; i++) target[i] = row[i];
                    for (var i = unit; i < count; i++) target[i] = (byte)(row[i] - row[i - unit]);
                    return;
                case 2:
                    for (var i = 0; i < count; i++) target[i] = (byte)(row[i] - above[i]);
                    return;
                case 3:
                    for (var i = 0; i < unit; i++) target[i] = (byte)(row[i] - (above[i] >> 1));
                    for (var i = unit; i < count; i++) target[i] = (byte)(row[i] - ((row[i - unit] + above[i]) >> 1));
                    return;
                default:
                    for (var i = 0; i < unit; i++) target[i] = (byte)(row[i] - above[i]);
                    for (var i = unit; i < count; i++) target[i] = (byte)(row[i] - PngReader.Paeth(row[i - unit], above[i], above[i - unit]));
                    return;
            }
        }

        /// <summary>1バイトを符号つきとみなしたときの絶対値。</summary>
        static int Magnitude(int v)
        {
            int s = (sbyte)v;
            var sign = s >> 31;
            return (s ^ sign) - sign;
        }

        static void WriteChunk(Stream output, string type, byte[] data)
        {
            var buffer = new byte[data.Length + 12];
            PutUInt32(buffer, 0, (uint)data.Length);
            Encoding.ASCII.GetBytes(type, 0, 4, buffer, 4);
            Buffer.BlockCopy(data, 0, buffer, 8, data.Length);
            PutUInt32(buffer, data.Length + 8, Checksums.Crc32(buffer, 4, data.Length + 4));
            output.Write(buffer, 0, buffer.Length);
        }

        static void PutUInt32(byte[] target, int offset, uint value)
        {
            target[offset] = (byte)(value >> 24);
            target[offset + 1] = (byte)(value >> 16);
            target[offset + 2] = (byte)(value >> 8);
            target[offset + 3] = (byte)value;
        }
    }
}
