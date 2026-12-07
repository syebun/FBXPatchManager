using System;
using System.Collections.Generic;
using System.Linq;
using Syebun.FbxPatchManager.Core.Manifest;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.Prefabs
{
    /// <summary>
    /// 生成方式に共通の手順。名前変更の対応表、差し替え前の記録、差し替え、参照の付け替え、補正、検査を受け持つ。
    /// </summary>
    public sealed class PrefabPipeline
    {
        readonly IReadOnlyList<IPrefabFixup> _fixups;
        readonly IReadOnlyList<IReportCheck> _checks;

        public PrefabPipeline(IReadOnlyList<IPrefabFixup> fixups, IReadOnlyList<IReportCheck> checks)
        {
            _fixups = fixups;
            _checks = checks;
        }

        /// <summary>名前変更の対応表（7.3）を、FBXのルート（instanceRoot）からのパスとして適用する。</summary>
        public void ApplyRenames(PrefabGenerationContext context, GameObject instanceRoot, PrefabReport report)
        {
            foreach (var entry in context.Request.RenameMap ?? new List<RenameEntry>())
            {
                if (string.IsNullOrEmpty(entry?.From) || string.IsNullOrEmpty(entry.To)) continue;
                var t = HierarchyPaths.Find(instanceRoot.transform, entry.From);
                if (t == null) continue;
                var newName = entry.To.Substring(entry.To.LastIndexOf('/') + 1);
                if (t.name == newName) continue;
                t.name = newName;
                // 記録しないと、差し替えの照合に新しい名前が使われない。
                PrefabUtility.RecordPrefabInstancePropertyModifications(t.gameObject);
                report.Notes.Add(Localization.L.Tr("report.renamed", entry.From, entry.To));
            }
        }

        /// <summary>差し替えの直前に呼ぶ。レンダラーの状態と、補正に必要な情報を控える。</summary>
        public void BeforeReplace(PrefabGenerationContext context, GameObject root)
        {
            context.CaptureRenderers(root);
            foreach (var f in _fixups) f.Capture(context, root);
        }

        /// <summary>インスタンスの参照元を差し替える。オーバーライドは可能な限り残す。</summary>
        public void Replace(PrefabGenerationContext context, GameObject instanceRoot, GameObject newSource)
        {
            var settings = new PrefabReplacingSettings
            {
                logInfo = false,
                changeRootNameToAssetName = false,
                objectMatchMode = context.Request.Matching == ObjectMatching.ByName ? ObjectMatchMode.ByName : ObjectMatchMode.ByHierarchy,
                prefabOverridesOptions = PrefabOverridesOptions.KeepAllPossibleOverrides,
            };
            PrefabUtility.ReplacePrefabAssetOfPrefabInstance(instanceRoot, newSource, settings, InteractionMode.AutomatedAction);
            RemoveOrphanedModifications(instanceRoot, AssetDatabase.GetAssetPath(newSource));
        }

        /// <summary>
        /// 差し替えで対応先が見つからなかったオーバーライドは、古い参照元のオブジェクトを指したまま一覧に残る。
        /// 適用はされないが、保存すると元ファイルへの参照が残るため取り除く（失われたものとしてレポートに載る）。
        /// </summary>
        static void RemoveOrphanedModifications(GameObject instanceRoot, string newSourcePath)
        {
            var modifications = PrefabUtility.GetPropertyModifications(instanceRoot);
            if (modifications == null) return;
            var kept = modifications
                .Where(m => m.target == null || string.Equals(AssetDatabase.GetAssetPath(m.target), newSourcePath, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (kept.Length != modifications.Length) PrefabUtility.SetPropertyModifications(instanceRoot, kept);
        }

        /// <summary>差し替えの後に呼ぶ。参照の付け替え、補正、検査の順に行う。</summary>
        public void AfterReplace(PrefabGenerationContext context, GameObject root, PrefabReport report)
        {
            ReferenceRemapper.Remap(root, context.Request.OriginalAssetPath, context.Request.OutputAssetPath, report);
            foreach (var f in _fixups) f.Apply(context, root, report);
            foreach (var c in _checks) c.Check(context, root, report);
        }

        /// <summary>Prefabとして保存する。失敗したら例外にする。</summary>
        public static void Save(GameObject root, string path)
        {
            PrefabUtility.SaveAsPrefabAsset(root, path, out var success);
            if (!success) throw new Core.FpmException(Core.FpmErrorCode.E06FileAccess, "failed to save prefab: " + path);
        }
    }
}
