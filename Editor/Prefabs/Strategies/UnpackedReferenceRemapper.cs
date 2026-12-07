using System;
using System.IO;
using Syebun.FbxPatchManager.Core.Abstractions;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.Prefabs.Strategies
{
    /// <summary>
    /// リンクのない（Unpack済みの）Prefab（内部設計書8.4）。開いて、Mesh・Avatarなどのサブアセット参照を
    /// 出力FBXのものへ付け替え、新しいパスへ保存する。
    /// </summary>
    [FpmOrder(20)]
    public sealed class UnpackedReferenceRemapper : IPrefabGenerationStrategy
    {
        public PrefabKind Kind => PrefabKind.Unpacked;

        public bool CanHandle(GameObject sourcePrefab, string originalAssetPath)
        {
            // 元ファイルのサブアセットを直接参照していれば、Prefabのファイルに元ファイルのGUIDが書かれている。
            var path = AssetDatabase.GetAssetPath(sourcePrefab);
            var guid = AssetDatabase.AssetPathToGUID(originalAssetPath);
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(guid)) return false;
            try
            {
                return File.ReadAllText(Services.FpmPaths.ToFull(path)).IndexOf(guid, StringComparison.Ordinal) >= 0;
            }
            catch (IOException)
            {
                return false;
            }
        }

        public void Generate(PrefabGenerationContext context, PrefabPipeline pipeline, PrefabReport report)
        {
            var contents = PrefabUtility.LoadPrefabContents(context.SourcePrefabPath);
            try
            {
                pipeline.BeforeReplace(context, contents);
                pipeline.AfterReplace(context, contents, report);
                PrefabPipeline.Save(contents, context.DestinationPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }
    }
}
