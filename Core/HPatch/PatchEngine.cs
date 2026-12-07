using System;
using System.IO;
using System.Threading;
using Syebun.FbxPatchManager.Core.Compression;

namespace Syebun.FbxPatchManager.Core.HPatch
{
    /// <summary>差分の型タグを見て適用の実装を選び、ファイル同士で差分を適用する入口。</summary>
    public sealed class PatchEngine
    {
        public DiffApplierRegistry Appliers { get; }
        public DecompressorRegistry Decompressors { get; }

        public PatchEngine(DiffApplierRegistry appliers, DecompressorRegistry decompressors)
        {
            Appliers = appliers;
            Decompressors = decompressors;
        }

        public static PatchEngine CreateDefault() =>
            new PatchEngine(DiffApplierRegistry.CreateDefault(), DecompressorRegistry.CreateDefault());

        public void Apply(Stream oldData, Stream diff, Stream output, IProgress<float> progress = null,
            CancellationToken token = default)
        {
            var tag = HDiffSf20Header.ReadTypeTag(diff);
            diff.Position = 0;
            Appliers.Get(tag).Apply(oldData, diff, output, Decompressors, progress, token);
        }

        /// <summary>ファイル同士で適用する。出力ファイルは作り直す。</summary>
        public void ApplyFile(string oldPath, string diffPath, string outputPath, IProgress<float> progress = null,
            CancellationToken token = default)
        {
            try
            {
                using (var oldData = new FileStream(oldPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
                using (var diff = new FileStream(diffPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
                using (var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    Apply(oldData, diff, output, progress, token);
                }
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
    }
}
