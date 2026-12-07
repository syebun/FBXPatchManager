using System.IO;
using Syebun.FbxPatchManager.Core.Abstractions;

namespace Syebun.FbxPatchManager.Core.Compression
{
    /// <summary>zstdの展開（ZstdSharp）。COCOToolsの既定 -c-zstd-21-24 の差分を展開できることを確認済み。</summary>
    [FpmOrder(0)]
    public sealed class ZstdDecompressor : IDecompressor
    {
        public string Name => "zstd";

        public Stream Open(Stream compressed)
        {
            return new ZstdSharp.DecompressionStream(compressed, 0, true, true);
        }
    }
}
