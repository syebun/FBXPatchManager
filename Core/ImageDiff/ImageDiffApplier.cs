using System;
using System.IO;
using System.Threading;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Core.Compression;

namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>
    /// 画像専用の差分（FPMIMG10）を当てる。元のPNGを画素に展開し、差分から改変後の画素を作って、PNGとして書き出す。
    /// 書き出し（PngWriter）はどの環境でも同じバイト列になるので、出力は配布者側のハッシュと必ず一致する。
    /// </summary>
    [FpmOrder(0)]
    public sealed class ImageDiffApplier : IDiffApplier
    {
        // 進み具合の割り当て（元の画像の展開、復号、書き出し）。
        const float ReadEnd = 0.05f, DecodeEnd = 0.75f;

        public string TypeTag => ImageDiffHeader.Tag;

        public void Apply(Stream oldData, Stream diff, Stream output, DecompressorRegistry decompressors,
            IProgress<float> progress, CancellationToken token)
        {
            PngImage result;
            int writer;
            using (var original = ReadBase(oldData))
            {
                progress?.Report(ReadEnd);
                token.ThrowIfCancellationRequested();
                diff.Position = 0;
                var header = ImageDiffHeader.Read(diff, original);
                // 書き出しは、差分を作ったときと同じ版で行う（いまの版で書くと、出力のハッシュが変わりうるため）。
                writer = header.Writer;
                result = Decode(original, header, diff, progress, token);
            }
            using (result)
            {
                PngWriter.Write(result, output, writer,
                    progress == null ? null : new Range(progress, DecodeEnd, 1f), token);
            }
        }

        static PngImage ReadBase(Stream stream)
        {
            if (stream.Length > int.MaxValue) throw new FpmException(FpmErrorCode.E02BaseMismatch, "base file is too large");
            stream.Position = 0;
            try
            {
                return PngReader.Read(ImageDiffHeader.ReadBytes(stream, (int)stream.Length));
            }
            catch (PngException e)
            {
                throw new FpmException(FpmErrorCode.E02BaseMismatch, "base is not a readable PNG: " + e.Message, e);
            }
        }

        static unsafe PngImage Decode(PngImage original, ImageDiffHeader header, Stream diff, IProgress<float> progress, CancellationToken token)
        {
            var result = new PngImage(header.Width, header.Height, header.ColorType, header.Chunks);
            try
            {
                if (!result.HasAlpha) ImageDiffCreator.MakeOpaque(original);
                if (header.Bands.Count == 0)
                {
                    // 画素に違いがない（チャンクや色の種類だけが違う）。
                    Buffer.MemoryCopy(original.Pixels, result.Pixels, result.PixelBytes, result.PixelBytes);
                    return result;
                }

                var data = ImageDiffHeader.ReadBytes(diff, (int)(diff.Length - diff.Position));
                var count = header.Bands.Count;
                var offsets = new int[count];
                var rows = new int[count];
                for (var i = 1; i < count; i++)
                {
                    offsets[i] = offsets[i - 1] + header.Bands[i - 1].Length;
                    rows[i] = rows[i - 1] + header.Bands[i - 1].TileRows;
                }
                var models = new ImageModel[count];
                ParallelWork.Run(count, i =>
                {
                    var band = header.Bands[i];
                    var area = ImageDiffCreator.Area(original, result, header, rows[i] * ImageModel.TileSize, band.TileRows);
                    using (var model = new ImageModel(area))
                    {
                        Volatile.Write(ref models[i], model);
                        model.Decode(data, offsets[i], band.Length, token);
                    }
                }, progress == null ? (Action)null : () => progress.Report(ReadEnd + (DecodeEnd - ReadEnd) * ImageDiffCreator.Fraction(models)), token);
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }

        sealed class Range : IProgress<float>
        {
            readonly IProgress<float> _target;
            readonly float _start;
            readonly float _end;

            public Range(IProgress<float> target, float start, float end)
            {
                _target = target;
                _start = start;
                _end = end;
            }

            public void Report(float value) => _target.Report(_start + (_end - _start) * value);
        }
    }
}
