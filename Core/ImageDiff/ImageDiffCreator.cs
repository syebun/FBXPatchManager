using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>
    /// 画像専用の差分を作る。ファイルのバイト列ではなく画素どうしを比べ、元の画像を手がかりに改変後の画素を表すため、
    /// 圧縮済みのPNGをそのまま比べるよりずっと小さくなる。作った差分はImageDiffApplierが当てる。
    /// </summary>
    public static unsafe class ImageDiffCreator
    {
        /// <summary>残差で送る画素がこれより少なければ、分けずに1本で符号化する。</summary>
        const long SplitThreshold = 400_000;
        /// <summary>これより多ければ、1本では試さずに最初から分ける（1本だと復号に長くかかるため）。</summary>
        const long AlwaysSplitThreshold = 3_000_000;
        const int MaxBands = 16;
        /// <summary>分けたことで増えてよい大きさの割合。</summary>
        const double SplitCost = 0.01;

        /// <summary>この組み合わせで差分を作れるか（大きさが同じ）。</summary>
        public static bool CanCreate(PngImage original, PngImage modified) =>
            original != null && modified != null && original.Width == modified.Width && original.Height == modified.Height;

        /// <summary>
        /// すべてのチャンネルの差がtolerance以下の画素を、元の画像の画素に合わせる。書き出しの丸めなどで
        /// 全体に入った、見分けのつかない差を取り除くために使う。戻り値は合わせた画素の数。
        /// </summary>
        public static long SnapSmallDifferences(PngImage original, PngImage modified, int tolerance)
        {
            if (!CanCreate(original, modified)) throw new ArgumentException("image sizes are different");
            var a = (uint*)original.Pixels;
            var b = (uint*)modified.Pixels;
            var count = (long)modified.Width * modified.Height;
            var opaque = modified.HasAlpha ? 0u : 0xFF000000u;
            var gray = modified.IsGray;
            long snapped = 0;
            for (long i = 0; i < count; i++)
            {
                uint o = a[i] | opaque, m = b[i];
                if (o == m) continue;
                if (gray && ((o & 255) != (o >> 8 & 255) || (o & 255) != (o >> 16 & 255))) continue;
                var near = true;
                for (var shift = 0; shift < 32 && near; shift += 8)
                {
                    var d = (int)(o >> shift & 255) - (int)(m >> shift & 255);
                    near = d <= tolerance && d >= -tolerance;
                }
                if (!near) continue;
                b[i] = o;
                snapped++;
            }
            return snapped;
        }

        /// <summary>originalからmodifiedへの差分を作ってoutputに書く。</summary>
        public static void Create(PngImage original, PngImage modified, Stream output, IProgress<float> progress = null, CancellationToken token = default)
        {
            if (!CanCreate(original, modified)) throw new ArgumentException("image sizes are different");
            var source = original;
            try
            {
                // 出力にアルファがなければ、元のアルファは使わない（適用する側も同じようにそろえる）。
                if (!modified.HasAlpha && !IsOpaque(original)) source = OpaqueCopy(original);
                var header = new ImageDiffHeader
                {
                    Width = modified.Width,
                    Height = modified.Height,
                    ColorType = modified.ColorType,
                    AlphaSame = SameAlpha(source, modified),
                };
                header.Chunks.AddRange(modified.Chunks);

                var bands = Encode(source, modified, header, progress, token);
                foreach (var data in bands.Data) header.Bands.Add(new ImageDiffHeader.Band { TileRows = bands.TileRows[header.Bands.Count], Length = data.Length });
                var head = header.ToBytes(original.Chunks);
                output.Write(head, 0, head.Length);
                foreach (var data in bands.Data) output.Write(data, 0, data.Length);
                progress?.Report(1f);
            }
            finally
            {
                if (source != original) source.Dispose();
            }
        }

        public static void CreateFile(PngImage original, PngImage modified, string outPath, IProgress<float> progress = null, CancellationToken token = default)
        {
            try
            {
                using (var stream = new FileStream(outPath, FileMode.Create, FileAccess.Write))
                    Create(original, modified, stream, progress, token);
            }
            catch (IOException e)
            {
                throw new FpmException(FpmErrorCode.E06FileAccess, e.Message, e);
            }
        }

        // ---- 帯に分けて符号化する

        /// <summary>帯の分け方と、その結果。</summary>
        sealed class Split
        {
            public int[] TileRows;
            public byte[][] Data;
            public ImageModel[] Models;
            public long Size => Data.Sum(d => (long)d.Length);
        }

        static Split Encode(PngImage original, PngImage modified, ImageDiffHeader header, IProgress<float> progress, CancellationToken token)
        {
            var work = EstimateWork(original, modified, out var changed, out var residual);
            if (!changed) return new Split { TileRows = Array.Empty<int>(), Data = Array.Empty<byte[]>() };

            // 1本で符号化すると一番小さいが、並列に進められない。新しい絵が多く、分けてもほとんど増えないときだけ分ける。
            var candidates = new List<Split>();
            if (residual < AlwaysSplitThreshold) candidates.Add(NewSplit(work, 1));
            if (residual >= AlwaysSplitThreshold) candidates.Add(NewSplit(work, (int)Math.Min(MaxBands, residual / 750_000)));
            else if (residual >= SplitThreshold)
                for (var n = 2; n <= 8; n *= 2) candidates.Add(NewSplit(work, n));

            var jobs = new List<(Split split, int band)>();
            foreach (var split in candidates)
                for (var i = 0; i < split.TileRows.Length; i++) jobs.Add((split, i));
            var longest = candidates[0];
            ParallelWork.Run(jobs.Count, index =>
            {
                var (split, band) = jobs[index];
                var first = split.TileRows.Take(band).Sum() * ImageModel.TileSize;
                var area = Area(original, modified, header, first, split.TileRows[band]);
                using (var model = new ImageModel(area))
                {
                    Volatile.Write(ref split.Models[band], model);
                    split.Data[band] = model.Encode(token);
                }
            }, progress == null ? (Action)null : () => progress.Report(Fraction(longest.Models)), token);

            var best = candidates[0];
            foreach (var split in candidates)
                if (split.TileRows.Length > best.TileRows.Length && split.Size <= candidates[0].Size * (1 + SplitCost)) best = split;
            return best;
        }

        internal static BandArea Area(PngImage original, PngImage modified, ImageDiffHeader header, int firstRow, int tileRows)
        {
            return new BandArea
            {
                Base = original.Pixels,
                Pixels = modified.Pixels,
                Width = header.Width,
                Height = header.Height,
                FirstRow = firstRow,
                EndRow = Math.Min(header.Height, firstRow + tileRows * ImageModel.TileSize),
                AlphaSame = header.AlphaSame,
                Gray = modified.IsGray,
            };
        }

        /// <summary>始まった帯の進み具合の平均（0〜1）。</summary>
        internal static float Fraction(ImageModel[] models)
        {
            float sum = 0;
            for (var i = 0; i < models.Length; i++)
            {
                var model = Volatile.Read(ref models[i]);
                if (model == null) continue;
                var total = Volatile.Read(ref model.ChangedTiles);
                if (total >= 0) sum += total == 0 ? 1f : (float)Volatile.Read(ref model.DoneTiles) / total;
            }
            return sum / models.Length;
        }

        static Split NewSplit(long[] work, int bands)
        {
            var rows = SplitRows(work, Math.Max(1, Math.Min(bands, work.Length)));
            return new Split { TileRows = rows, Data = new byte[rows.Length][], Models = new ImageModel[rows.Length] };
        }

        /// <summary>かかる手間がなるべく同じになるように、タイルの行を分ける。戻り値は帯ごとの行数。</summary>
        internal static int[] SplitRows(long[] work, int bands)
        {
            long total = 0;
            foreach (var w in work) total += w + 1;
            var result = new List<int>();
            long sum = 0;
            var start = 0;
            for (var i = 0; i < work.Length; i++)
            {
                sum += work[i] + 1;
                var remainingRows = work.Length - 1 - i;
                var remainingBands = bands - result.Count - 1;
                if (remainingBands > 0 && (sum * bands >= total * (result.Count + 1) || remainingRows == remainingBands))
                {
                    result.Add(i + 1 - start);
                    start = i + 1;
                }
            }
            if (work.Length > start) result.Add(work.Length - start);
            return result.ToArray();
        }

        /// <summary>
        /// 符号化せずに、残差で送ることになる画素の数を見積もる（モデルの対応表と同じ考え方で数える）。
        /// 戻り値はタイルの行ごとの手間の目安。
        /// </summary>
        static long[] EstimateWork(PngImage original, PngImage modified, out bool changed, out long residual)
        {
            const int bits = 20;
            var work = new long[ImageModel.TileRows(modified.Height)];
            changed = false;
            residual = 0;
            using (var memory = new NativeBuffer(8L << bits, true))
            {
                var keys = (uint*)memory.Pointer;
                var values = keys + (1 << bits);
                for (var y = 0; y < modified.Height; y++)
                {
                    var a = (uint*)original.Pixels + (long)y * modified.Width;
                    var b = (uint*)modified.Pixels + (long)y * modified.Width;
                    long changes = 0, misses = 0;
                    for (var x = 0; x < modified.Width; x++)
                    {
                        if (a[x] == b[x]) continue;
                        changes++;
                        var h = a[x] * 0x9E3779B1u >> (32 - bits);
                        if (keys[h] == a[x] && values[h] == b[x]) continue;
                        keys[h] = a[x];
                        values[h] = b[x];
                        misses++;
                    }
                    if (changes > 0) changed = true;
                    residual += misses;
                    work[y / ImageModel.TileSize] += changes + misses * 8;
                }
            }
            return work;
        }

        static bool IsOpaque(PngImage image)
        {
            if (!image.HasAlpha) return true;
            var p = (uint*)image.Pixels;
            var count = (long)image.Width * image.Height;
            for (long i = 0; i < count; i++)
                if (p[i] < 0xFF000000u) return false;
            return true;
        }

        static bool SameAlpha(PngImage a, PngImage b)
        {
            var p = (uint*)a.Pixels;
            var q = (uint*)b.Pixels;
            var count = (long)a.Width * a.Height;
            for (long i = 0; i < count; i++)
                if (((p[i] ^ q[i]) & 0xFF000000u) != 0) return false;
            return true;
        }

        static PngImage OpaqueCopy(PngImage image)
        {
            var copy = new PngImage(image.Width, image.Height, image.ColorType, image.Chunks);
            var p = (uint*)image.Pixels;
            var q = (uint*)copy.Pixels;
            var count = (long)image.Width * image.Height;
            for (long i = 0; i < count; i++) q[i] = p[i] | 0xFF000000u;
            return copy;
        }

        internal static void MakeOpaque(PngImage image)
        {
            var p = (uint*)image.Pixels;
            var count = (long)image.Width * image.Height;
            for (long i = 0; i < count; i++) p[i] |= 0xFF000000u;
        }
    }
}
