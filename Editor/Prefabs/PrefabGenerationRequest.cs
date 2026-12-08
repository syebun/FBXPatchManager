using System.Collections.Generic;
using System.Linq;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Settings;

namespace Syebun.FbxPatchManager.Prefabs
{
    /// <summary>Prefab生成の指示。画面・パッチ管理・テスト適用から同じ形で渡す。</summary>
    public sealed class PrefabGenerationRequest
    {
        /// <summary>元ファイル（元FBX）のアセットパス。</summary>
        public string OriginalAssetPath;
        /// <summary>出力ファイル（出力FBX）のアセットパス。</summary>
        public string OutputAssetPath;
        /// <summary>元Prefabのアセットパス（複数可）。</summary>
        public List<string> SourcePrefabPaths = new List<string>();
        /// <summary>生成先フォルダ。空なら出力ファイルと同じフォルダ。</summary>
        public string DestinationFolder;
        /// <summary>生成名の規則。{SourcePrefab} {PatchName} {Version} {OutputName} を置き換える。</summary>
        public string NameRule = DefaultNameRule;
        public string PatchName;
        public string PatchVersion;
        /// <summary>名前変更の対応表（旧パス → 新パス、ルートからの相対パス）。</summary>
        public List<RenameEntry> RenameMap = new List<RenameEntry>();
        /// <summary>マテリアルスロットの差し替え（配布者の指定）。</summary>
        public List<MaterialAssignment> MaterialMap = new List<MaterialAssignment>();
        public ObjectMatching Matching = ObjectMatching.ByHierarchy;
        /// <summary>多段のVariantで、段の構成を保って各段を複製するか（既定は1段にまとめる）。</summary>
        public bool KeepVariantChain;
        /// <summary>上書きしてよい既存の生成物（同じ適用記録の生成物）。これ以外の同名ファイルは別名にする。</summary>
        public List<string> OverwritablePaths = new List<string>();
        public bool ClearBlueprintId = FpmSettings.ClearBlueprintId;
        public bool FixBlendShapeIndices = FpmSettings.FixBlendShapeIndices;

        public const string DefaultNameRule = "{SourcePrefab}_{PatchName}";

        /// <summary>マニフェストのprefab規則とパッチ情報から既定値を埋める。</summary>
        public static PrefabGenerationRequest FromManifest(PatchManifest manifest, string originalAssetPath, string outputAssetPath)
        {
            var rule = manifest?.Target?.Prefab;
            var request = new PrefabGenerationRequest
            {
                OriginalAssetPath = originalAssetPath,
                OutputAssetPath = outputAssetPath,
                PatchName = manifest?.DisplayName,
                PatchVersion = manifest?.Version,
            };
            if (rule != null)
            {
                if (!string.IsNullOrWhiteSpace(rule.NameRule)) request.NameRule = rule.NameRule;
                if (rule.RenameMap != null) request.RenameMap.AddRange(rule.RenameMap);
                if (rule.MaterialMap != null) request.MaterialMap.AddRange(rule.MaterialMap.Where(a => a != null));
            }
            return request;
        }
    }
}
