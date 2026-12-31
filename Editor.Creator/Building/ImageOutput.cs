using System;
using System.IO;
using System.Threading;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.ImageDiff;

namespace Syebun.FbxPatchManager.Creator.Building
{
    /// <summary>
    /// 画像専用の差分で配る出力ファイル。改変ファイルの画素を（指定があれば小さな差を元画像に合わせてから）PNGに書き直したもの。
    /// 改変ファイルそのものを出力にすると、差分に「PNGの圧縮のしかた」まで入れることになり大きくなるため、
    /// どの環境でも同じバイト列になる書き出し（PngWriter）を通したものを出力とする。
    /// </summary>
    public sealed class ImageOutput : IDisposable
    {
        public PngImage Image { get; }
        public string FullPath { get; }
        public long Size { get; }
        public string Sha256 { get; }
        public ImageRecipe Recipe { get; }
        /// <summary>元画像に合わせた画素の数。</summary>
        public long SnappedPixels { get; }

        ImageOutput(PngImage image, string path, ImageRecipe recipe, long snapped)
        {
            Image = image;
            FullPath = path;
            Recipe = recipe;
            SnappedPixels = snapped;
            Size = new FileInfo(path).Length;
            Sha256 = Sha256Hasher.ComputeFile(path);
        }

        /// <param name="modifiedPath">改変ファイル（PNG）。扱えないPNGならPngException。</param>
        /// <param name="referencePath">小さな差を合わせる元画像。recipe.toleranceが0なら使わない。</param>
        /// <param name="outputPath">書き出し先。</param>
        public static ImageOutput Create(string modifiedPath, ImageRecipe recipe, string referencePath, string outputPath,
            IProgress<float> progress = null, CancellationToken token = default)
        {
            var image = PngReader.ReadFile(modifiedPath);
            try
            {
                long snapped = 0;
                if (recipe.tolerance > 0)
                    using (var reference = PngReader.ReadFile(referencePath))
                        snapped = ImageDiffCreator.SnapSmallDifferences(reference, image, recipe.tolerance);
                PngWriter.WriteFile(image, outputPath, recipe.pngWriter, progress, token);
                return new ImageOutput(image, outputPath, recipe, snapped);
            }
            catch
            {
                image.Dispose();
                throw;
            }
        }

        public void Dispose() => Image.Dispose();
    }
}
