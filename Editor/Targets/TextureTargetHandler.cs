using System.Collections.Generic;
using System.IO;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Core.Manifest;

namespace Syebun.FbxPatchManager.Targets
{
    /// <summary>テクスチャ。候補はベースや出力と同じ拡張子のファイルだけに絞る（外部仕様書5.6）。</summary>
    [FpmOrder(0)]
    public sealed class TextureTargetHandler : TargetHandlerBase
    {
        /// <summary>テクスチャとして扱う拡張子（パッチプロジェクトで指定できるファイルの判定にも使う）。</summary>
        public static readonly string[] CommonExtensions = { ".png", ".psd", ".tga", ".jpg", ".jpeg", ".tif", ".tiff", ".exr", ".bmp", ".gif", ".hdr" };

        public override string Type => TargetTypes.Texture;
        public override bool SupportsPrefabGeneration => false;

        public override IReadOnlyCollection<string> GetCandidateExtensions(PatchTarget target)
        {
            var set = new HashSet<string>();
            foreach (var b in target.Bases)
            {
                AddExtension(set, b.Hints?.FileName);
                AddExtension(set, b.Hints?.Path);
            }
            AddExtension(set, target.Output?.FileName);
            return set.Count > 0 ? (IReadOnlyCollection<string>)set : CommonExtensions;
        }

        static void AddExtension(HashSet<string> set, string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            var ext = Path.GetExtension(name).ToLowerInvariant();
            if (!string.IsNullOrEmpty(ext)) set.Add(ext);
        }
    }
}
