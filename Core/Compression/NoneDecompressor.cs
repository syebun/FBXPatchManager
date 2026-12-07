using System.IO;
using Syebun.FbxPatchManager.Core.Abstractions;

namespace Syebun.FbxPatchManager.Core.Compression
{
    /// <summary>圧縮なし（-c-no）。ヘッダの圧縮方式名は空文字になる。</summary>
    [FpmOrder(0)]
    public sealed class NoneDecompressor : IDecompressor
    {
        public string Name => "";

        public Stream Open(Stream compressed) => compressed;
    }
}
