using System;
using System.IO;
using System.Threading;
using Syebun.FbxPatchManager.Core.Compression;

namespace Syebun.FbxPatchManager.Core.Abstractions
{
    /// <summary>差分形式ごとの適用処理。差分の先頭にある型タグ（例: HDIFFSF20）で選ばれる。</summary>
    public interface IDiffApplier
    {
        /// <summary>この実装が扱う型タグ。</summary>
        string TypeTag { get; }

        /// <summary>
        /// 差分を適用する。
        /// </summary>
        /// <param name="oldData">ベース（シーク可能）。</param>
        /// <param name="diff">差分（シーク可能、位置0から）。</param>
        /// <param name="output">出力先。</param>
        void Apply(Stream oldData, Stream diff, Stream output, DecompressorRegistry decompressors,
            IProgress<float> progress, CancellationToken token);
    }
}
