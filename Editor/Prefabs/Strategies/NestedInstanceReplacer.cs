using System;
using System.Collections.Generic;
using System.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Abstractions;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.Prefabs.Strategies
{
    /// <summary>
    /// 元FBXを内部にネストした通常のPrefab（内部設計書8.3）。LoadPrefabContentsで開いた中で、
    /// 参照元が元FBXのネストしたインスタンスを出力FBXへ差し替え、新しいパスへ保存する。元Prefabは保存しない。
    /// </summary>
    [FpmOrder(10)]
    public sealed class NestedInstanceReplacer : IPrefabGenerationStrategy
    {
        public PrefabKind Kind => PrefabKind.Nested;

        public bool CanHandle(GameObject sourcePrefab, string originalAssetPath)
        {
            if (PrefabUtility.GetPrefabAssetType(sourcePrefab) != PrefabAssetType.Regular) return false;
            foreach (var t in sourcePrefab.GetComponentsInChildren<Transform>(true))
            {
                var src = PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject);
                if (src != null && src.transform.parent == null &&
                    string.Equals(AssetDatabase.GetAssetPath(src), originalAssetPath, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public void Generate(PrefabGenerationContext context, PrefabPipeline pipeline, PrefabReport report)
        {
            var request = context.Request;
            var output = AssetDatabase.LoadAssetAtPath<GameObject>(request.OutputAssetPath)
                         ?? throw new FpmException(FpmErrorCode.E06FileAccess, "output model not found: " + request.OutputAssetPath);
            var contents = PrefabUtility.LoadPrefabContents(context.SourcePrefabPath);
            try
            {
                var nested = FindNestedRoots(contents, request.OriginalAssetPath);
                if (nested.Count == 0) throw new FpmException(FpmErrorCode.E07ManifestInvalid, "no nested instance of the original");

                foreach (var instance in nested) pipeline.ApplyRenames(context, instance, report);
                var before = nested.Select(OverrideSnapshot.Capture).ToList();
                pipeline.BeforeReplace(context, contents);
                for (var i = 0; i < nested.Count; i++)
                {
                    pipeline.Replace(context, nested[i], output);
                    before[i].CompareWith(OverrideSnapshot.Capture(nested[i]), report);
                }
                pipeline.AfterReplace(context, contents, report);
                PrefabPipeline.Save(contents, context.DestinationPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        static List<GameObject> FindNestedRoots(GameObject contents, string originalAssetPath)
        {
            var result = new List<GameObject>();
            foreach (var t in contents.GetComponentsInChildren<Transform>(true))
            {
                var go = t.gameObject;
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(go)) continue;
                if (string.Equals(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go), originalAssetPath, StringComparison.OrdinalIgnoreCase))
                    result.Add(go);
            }
            return result;
        }
    }
}
