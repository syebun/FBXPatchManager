using System;
using System.Collections.Generic;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Abstractions;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Syebun.FbxPatchManager.Prefabs.Strategies
{
    /// <summary>
    /// 元FBXのVariant（多段を含む）を、出力FBXのVariantとして作り直す（内部設計書8.2）。
    /// 既定は各段の変更を1段にまとめる。KeepVariantChainでは、元FBXに近い段から順に1段ずつ作り直す。
    /// </summary>
    [FpmOrder(0)]
    public sealed class VariantRebaser : IPrefabGenerationStrategy
    {
        const int MaxDepth = 32;

        public PrefabKind Kind => PrefabKind.Variant;

        public bool CanHandle(GameObject sourcePrefab, string originalAssetPath) =>
            PrefabUtility.GetPrefabAssetType(sourcePrefab) == PrefabAssetType.Variant &&
            Chain(sourcePrefab, originalAssetPath) != null;

        /// <summary>元Prefabから元FBXの手前までの段（[0]が元Prefab、最後が元FBXの直接のVariant）。届かなければnull。</summary>
        public static List<GameObject> Chain(GameObject sourcePrefab, string originalAssetPath)
        {
            var chain = new List<GameObject>();
            var current = sourcePrefab;
            for (var i = 0; i < MaxDepth && current != null; i++)
            {
                chain.Add(current);
                var parent = PrefabUtility.GetCorrespondingObjectFromSource(current);
                if (parent == null) return null;
                if (string.Equals(AssetDatabase.GetAssetPath(parent), originalAssetPath, StringComparison.OrdinalIgnoreCase)) return chain;
                current = parent;
            }
            return null;
        }

        public void Generate(PrefabGenerationContext context, PrefabPipeline pipeline, PrefabReport report)
        {
            var request = context.Request;
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(context.SourcePrefabPath);
            var output = AssetDatabase.LoadAssetAtPath<GameObject>(request.OutputAssetPath)
                         ?? throw new FpmException(FpmErrorCode.E06FileAccess, "output model not found: " + request.OutputAssetPath);
            var chain = Chain(source, request.OriginalAssetPath)
                        ?? throw new FpmException(FpmErrorCode.E07ManifestInvalid, "not a variant of the original: " + context.SourcePrefabPath);

            if (!request.KeepVariantChain || chain.Count == 1)
            {
                Rebase(context, pipeline, report, source, output, unpackUntilOriginal: true, context.DestinationPath, collectOverrides: true);
                return;
            }

            // 段の構成を保つ：元FBXに近い段から作り、次の段はその生成物を参照元にする。
            Object previous = output;
            for (var i = chain.Count - 1; i >= 0; i--)
            {
                var level = chain[i];
                var isLast = i == 0;
                var destination = isLast ? context.DestinationPath : context.DestinationFor(AssetDatabase.GetAssetPath(level));
                var levelReport = isLast ? report : new PrefabReport();
                Rebase(context, pipeline, levelReport, level, (GameObject)previous, unpackUntilOriginal: i == chain.Count - 1, destination, collectOverrides: isLast);
                if (!isLast)
                {
                    report.AdditionalGeneratedPaths.Add(destination);
                    report.Notes.Add(Localization.L.Tr("report.chainLevel", AssetDatabase.GetAssetPath(level), destination));
                }
                previous = AssetDatabase.LoadAssetAtPath<GameObject>(destination);
            }
        }

        /// <summary>
        /// 1つのVariantを作り直す。unpackUntilOriginalなら元FBXのインスタンスになるまでUnpackし、
        /// そうでなければ1回だけUnpackして、直前に生成した段へ差し替える。
        /// </summary>
        void Rebase(PrefabGenerationContext context, PrefabPipeline pipeline, PrefabReport report, GameObject prefab, GameObject newSource,
            bool unpackUntilOriginal, string destination, bool collectOverrides)
        {
            using (var scene = new TemporaryScene())
            {
                var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene.Scene);
                if (unpackUntilOriginal)
                {
                    for (var i = 0; i < MaxDepth; i++)
                    {
                        var src = PrefabUtility.GetCorrespondingObjectFromSource(root);
                        if (src == null) throw new FpmException(FpmErrorCode.E07ManifestInvalid, "lost prefab link while unpacking");
                        if (string.Equals(AssetDatabase.GetAssetPath(src), context.Request.OriginalAssetPath, StringComparison.OrdinalIgnoreCase)) break;
                        PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
                    }
                    pipeline.ApplyRenames(context, root, report);
                }
                else
                {
                    PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
                }

                var before = OverrideSnapshot.Capture(root);
                pipeline.BeforeReplace(context, root);
                pipeline.Replace(context, root, newSource);
                var after = OverrideSnapshot.Capture(root);
                if (collectOverrides) before.CompareWith(after, report);
                pipeline.AfterReplace(context, root, report);
                PrefabPipeline.Save(root, destination);
                Object.DestroyImmediate(root);
            }
        }
    }
}
