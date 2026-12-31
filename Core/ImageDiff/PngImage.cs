using System;
using System.Collections.Generic;

namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>PNGの色の種類。値はPNGのIHDRのものと同じ。</summary>
    public enum PngColorType : byte
    {
        Gray = 0,
        Rgb = 2,
        Palette = 3,
        GrayAlpha = 4,
        Rgba = 6,
    }

    /// <summary>画素以外のデータ（色の情報など）。</summary>
    public sealed class PngChunk
    {
        public string Type { get; }
        public byte[] Data { get; }

        public PngChunk(string type, byte[] data)
        {
            Type = type;
            Data = data;
        }

        public bool SameAs(PngChunk other)
        {
            if (other == null || other.Type != Type || other.Data.Length != Data.Length) return false;
            for (var i = 0; i < Data.Length; i++)
                if (Data[i] != other.Data[i]) return false;
            return true;
        }
    }

    /// <summary>この読み込みでは扱えないPNG（16bitなど）、または壊れたPNG。</summary>
    public sealed class PngException : Exception
    {
        /// <summary>壊れているのではなく、対応していない形式か。</summary>
        public bool Unsupported { get; }

        public PngException(string message, bool unsupported = false) : base(message)
        {
            Unsupported = unsupported;
        }
    }

    /// <summary>
    /// 展開したPNG。画素はRGBA 8bit（透明な画素の色も残す）。Disposeで画素のメモリを返す。
    /// </summary>
    public sealed unsafe class PngImage : IDisposable
    {
        internal const int MaxDimension = 16384;
        /// <summary>扱う画素の数の上限（8192×8192）。1枚で256MBになり、これより大きいと環境によってはメモリが足りなくなるため。</summary>
        internal const long MaxPixels = 1L << 26;

        readonly NativeBuffer _pixels;

        public int Width { get; }
        public int Height { get; }
        /// <summary>書き出すときの色の種類（パレットはRGBかRGBA、透明色つきはアルファつきに読み替えたもの）。</summary>
        public PngColorType ColorType { get; }
        /// <summary>残す補助チャンク（元のファイルでの順）。</summary>
        public IReadOnlyList<PngChunk> Chunks { get; }

        internal byte* Pixels => _pixels.Pointer;
        internal long PixelBytes => (long)Width * Height * 4;

        public bool HasAlpha => ColorType == PngColorType.Rgba || ColorType == PngColorType.GrayAlpha;
        public bool IsGray => ColorType == PngColorType.Gray || ColorType == PngColorType.GrayAlpha;

        internal PngImage(int width, int height, PngColorType colorType, IReadOnlyList<PngChunk> chunks)
        {
            Width = width;
            Height = height;
            ColorType = colorType;
            Chunks = chunks;
            _pixels = new NativeBuffer((long)width * height * 4, false);
        }

        /// <summary>1画素（RGBA）。確認やテスト用。</summary>
        public uint GetPixel(int x, int y)
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) throw new ArgumentOutOfRangeException();
            return ((uint*)Pixels)[(long)y * Width + x];
        }

        /// <summary>すべての画素が同じか（大きさが違えばfalse）。</summary>
        public bool SamePixels(PngImage other)
        {
            if (other.Width != Width || other.Height != Height) return false;
            var a = (uint*)Pixels;
            var b = (uint*)other.Pixels;
            var count = (long)Width * Height;
            for (long i = 0; i < count; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        public void Dispose() => _pixels.Dispose();
    }
}
