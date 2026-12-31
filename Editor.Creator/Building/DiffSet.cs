using System.Collections.Generic;
using System.Linq;

namespace Syebun.FbxPatchManager.Creator.Building
{
    /// <summary>1つのベースからの差分ファイル。</summary>
    sealed class DiffFile
    {
        public BuildBase Base;
        public string FullPath;
        public long Size;
        /// <summary>取り込んだ既存差分か。</summary>
        public bool Imported;
        /// <summary>画像専用の差分か（falseならHDiffPatch形式）。</summary>
        public bool Image;
    }

    /// <summary>1つの方式で作った、出力ファイルと全ベース分の差分。</summary>
    sealed class DiffSet
    {
        public long OutputSize;
        public string OutputSha256;
        /// <summary>画像専用の差分での出力の作り方。従来の方式ならIsUsedがfalse。</summary>
        public ImageRecipe Recipe = new ImageRecipe();
        public readonly List<DiffFile> Diffs = new List<DiffFile>();
        /// <summary>この方式を選んだときに結果に出す補足。</summary>
        public readonly List<string> Notes = new List<string>();

        public long TotalSize => Diffs.Sum(d => d.Size);
    }
}
