using System;
using System.Collections.Generic;

namespace Syebun.FbxPatchManager.Core.Abstractions
{
    /// <summary>検出の候補になるファイル。</summary>
    public sealed class CatalogFile
    {
        /// <summary>プロジェクトからの相対パス（Assets/...）。</summary>
        public string AssetPath { get; }
        /// <summary>絶対パス。</summary>
        public string FullPath { get; }
        public long Size { get; }
        public DateTime LastWriteTimeUtc { get; }

        public CatalogFile(string assetPath, string fullPath, long size, DateTime lastWriteTimeUtc)
        {
            AssetPath = assetPath;
            FullPath = fullPath;
            Size = size;
            LastWriteTimeUtc = lastWriteTimeUtc;
        }

        public string FileName => System.IO.Path.GetFileName(AssetPath);
    }

    /// <summary>候補ファイルの列挙。Unity側の実装と、テスト用の偽実装を差し替えられるようにする。</summary>
    public interface IFileCatalog
    {
        /// <summary>指定した拡張子（小文字、ドット付き）のファイルを列挙する。</summary>
        IEnumerable<CatalogFile> Enumerate(IReadOnlyCollection<string> extensions);

        /// <summary>指定したパスのファイルを返す。なければnull。</summary>
        CatalogFile Find(string assetPath);
    }

    /// <summary>ファイルのSHA-256を返す。キャッシュ付きの実装を差し替えられるようにする。</summary>
    public interface IHashProvider
    {
        string GetSha256(CatalogFile file);
    }
}
