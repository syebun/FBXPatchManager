using System.IO;

namespace Syebun.FbxPatchManager.Core.Abstractions
{
    /// <summary>差分本体の展開。差分ヘッダの圧縮方式名（例: zstd）で選ばれる。</summary>
    public interface IDecompressor
    {
        /// <summary>圧縮方式名。HDiffPatchのヘッダに書かれる名前と同じにする。</summary>
        string Name { get; }

        /// <summary>圧縮データを読む展開ストリームを返す。返したストリームを閉じても元のストリームは閉じない。</summary>
        Stream Open(Stream compressed);
    }
}
