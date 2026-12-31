using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Syebun.FbxPatchManager.Core.HDiff;
using Syebun.FbxPatchManager.Core.HPatch;

namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>
    /// 画像専用の差分（FPMIMG10）のヘッダ。数はHDiffPatchと同じ可変長整数で書く。
    ///
    ///   "FPMIMG10&amp;"
    ///   モデルの版（1バイト）、PNGの書き出しの版（1バイト）
    ///   幅、高さ、出力の色の種類（1バイト）、フラグ（1バイト。bit0=アルファは元と同じ）
    ///   残すチャンクの数。続けてそれぞれ：種類（4バイト）、置き場所（1バイト。0=続けて長さと中身、1=元のPNGと同じ）
    ///   帯の数。続けてそれぞれ：帯のタイルの行数、データの長さ
    ///   帯のデータ（ImageModelの符号）
    /// </summary>
    internal sealed class ImageDiffHeader
    {
        public const string Tag = "FPMIMG10";
        public const int ModelVersion = 1;

        const int MaxChunks = 64, MaxChunkBytes = 1 << 24;
        const byte AlphaSameFlag = 1;

        public struct Band
        {
            public int TileRows;
            public int Length;
        }

        public int Model = ModelVersion;
        public int Writer = PngWriter.CurrentVersion;
        public int Width;
        public int Height;
        public PngColorType ColorType;
        public bool AlphaSame;
        public readonly List<PngChunk> Chunks = new List<PngChunk>();
        public readonly List<Band> Bands = new List<Band>();

        public byte[] ToBytes(IReadOnlyList<PngChunk> baseChunks)
        {
            var output = new List<byte>();
            output.AddRange(Encoding.ASCII.GetBytes(Tag + "&"));
            output.Add((byte)Model);
            output.Add((byte)Writer);
            VarIntWriter.Write(output, (ulong)Width);
            VarIntWriter.Write(output, (ulong)Height);
            output.Add((byte)ColorType);
            output.Add(AlphaSame ? AlphaSameFlag : (byte)0);
            VarIntWriter.Write(output, (ulong)Chunks.Count);
            foreach (var chunk in Chunks)
            {
                output.AddRange(Encoding.ASCII.GetBytes(chunk.Type));
                if (chunk.SameAs(Find(baseChunks, chunk.Type)))
                {
                    output.Add(1);
                    continue;
                }
                output.Add(0);
                VarIntWriter.Write(output, (ulong)chunk.Data.Length);
                output.AddRange(chunk.Data);
            }
            VarIntWriter.Write(output, (ulong)Bands.Count);
            foreach (var band in Bands)
            {
                VarIntWriter.Write(output, (ulong)band.TileRows);
                VarIntWriter.Write(output, (ulong)band.Length);
            }
            return output.ToArray();
        }

        /// <summary>ヘッダを読む。streamは帯のデータの先頭まで進む。</summary>
        /// <param name="baseImage">元の画像。大きさが合うかを確かめ、「元と同じ」チャンクをここから取る。</param>
        public static ImageDiffHeader Read(Stream stream, PngImage baseImage)
        {
            foreach (var c in Tag + "&")
                if (stream.ReadByte() != c) throw new FpmException(FpmErrorCode.E07ManifestInvalid, "not an image diff");
            var header = new ImageDiffHeader { Model = ReadByte(stream), Writer = ReadByte(stream) };
            if (header.Model != ModelVersion || !PngWriter.Supports(header.Writer))
                throw new FpmException(FpmErrorCode.E05ToolTooOld, $"image diff version {header.Model}.{header.Writer} is not supported");
            header.Width = ReadInt(stream, PngImage.MaxDimension);
            header.Height = ReadInt(stream, PngImage.MaxDimension);
            if (header.Width != baseImage.Width || header.Height != baseImage.Height)
                throw new FpmException(FpmErrorCode.E02BaseMismatch, $"base image is {baseImage.Width}x{baseImage.Height}, diff is for {header.Width}x{header.Height}");
            header.ColorType = (PngColorType)ReadByte(stream);
            if (header.ColorType != PngColorType.Gray && header.ColorType != PngColorType.Rgb && header.ColorType != PngColorType.GrayAlpha && header.ColorType != PngColorType.Rgba)
                throw Corrupted("color type");
            header.AlphaSame = (ReadByte(stream) & AlphaSameFlag) != 0;

            var chunks = ReadInt(stream, MaxChunks);
            for (var i = 0; i < chunks; i++)
            {
                var type = Encoding.ASCII.GetString(ReadBytes(stream, 4));
                if (ReadByte(stream) == 1)
                    header.Chunks.Add(Find(baseImage.Chunks, type) ?? throw new FpmException(FpmErrorCode.E02BaseMismatch, "base image has no chunk " + type));
                else
                    header.Chunks.Add(new PngChunk(type, ReadBytes(stream, ReadInt(stream, MaxChunkBytes))));
            }

            var tileRows = ImageModel.TileRows(header.Height);
            var bands = ReadInt(stream, tileRows);
            var rows = 0;
            long total = 0;
            for (var i = 0; i < bands; i++)
            {
                var band = new Band { TileRows = ReadInt(stream, tileRows), Length = ReadInt(stream, int.MaxValue) };
                if (band.TileRows == 0) throw Corrupted("empty band");
                rows += band.TileRows;
                total += band.Length;
                header.Bands.Add(band);
            }
            if (bands > 0 && rows != tileRows) throw Corrupted("bands do not cover the image");
            if (total != stream.Length - stream.Position) throw Corrupted("data length");
            return header;
        }

        static PngChunk Find(IReadOnlyList<PngChunk> chunks, string type)
        {
            foreach (var chunk in chunks)
                if (chunk.Type == type) return chunk;
            return null;
        }

        static int ReadByte(Stream stream)
        {
            var c = stream.ReadByte();
            if (c < 0) throw Corrupted("unexpected end");
            return c;
        }

        static int ReadInt(Stream stream, int max)
        {
            var value = VarInt.Read(stream);
            if (value > (ulong)max) throw Corrupted("value is out of range");
            return (int)value;
        }

        internal static byte[] ReadBytes(Stream stream, int count)
        {
            if (count > stream.Length - stream.Position) throw Corrupted("unexpected end");
            var data = new byte[count];
            var read = 0;
            while (read < count)
            {
                var n = stream.Read(data, read, count - read);
                if (n <= 0) throw Corrupted("unexpected end");
                read += n;
            }
            return data;
        }

        static FpmException Corrupted(string detail) => new FpmException(FpmErrorCode.E03DiffCorrupted, "image diff: " + detail);
    }
}
