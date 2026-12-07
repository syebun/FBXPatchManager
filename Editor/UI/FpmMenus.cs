using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.Package;
using Syebun.FbxPatchManager.Importing;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Services;
using UnityEditor;

namespace Syebun.FbxPatchManager.UI
{
    /// <summary>右クリックメニュー（外部仕様書10章）。選択中のアセットの種類で表示を切り替える。</summary>
    static class FpmMenus
    {
        const string Root = "Assets/FBX Patch Manager/";
        static readonly string[] TargetExtensions =
            { ".fbx", ".png", ".psd", ".tga", ".jpg", ".jpeg", ".tif", ".tiff", ".exr", ".bmp", ".gif", ".hdr" };

        static string SelectedPath => Selection.activeObject != null ? AssetDatabase.GetAssetPath(Selection.activeObject) : null;

        static bool IsPatch(string path) => path != null && path.EndsWith(PatchPackage.Extension, StringComparison.OrdinalIgnoreCase);

        [MenuItem(Root + "Find Patches for This File", true)]
        static bool ValidateFind() => SelectedPath != null && TargetExtensions.Contains(Path.GetExtension(SelectedPath).ToLowerInvariant());

        [MenuItem(Root + "Find Patches for This File", false, 2000)]
        static void Find()
        {
            var path = SelectedPath;
            var sha = Sha256Hasher.ComputeFile(FpmPaths.ToFull(path));
            var hits = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:" + nameof(FbxPatchAsset)))
            {
                var patchPath = AssetDatabase.GUIDToAssetPath(guid);
                var manifest = AssetDatabase.LoadAssetAtPath<FbxPatchAsset>(patchPath)?.Manifest;
                var target = manifest?.Target;
                if (target == null) continue;
                var known = target.Bases.Any(b => Sha256Hasher.Equal(b.Sha256, sha)) ||
                            Sha256Hasher.Equal(target.Output.Sha256, sha) ||
                            (manifest.History?.Any(h => Sha256Hasher.Equal(h.OutputSha256, sha)) ?? false);
                if (known) hits.Add(patchPath);
            }

            if (hits.Count == 0)
                EditorUtility.DisplayDialog("FBX Patch Manager", L.Tr("menu.noPatch", Path.GetFileName(path)), "OK");
            else if (hits.Count == 1)
                PatchManagerWindow.Open(hits[0], path);
            else
                PatchManagerWindow.Open(hits);
        }

        [MenuItem(Root + "Apply...", true)]
        static bool ValidateApply() => IsPatch(SelectedPath);

        [MenuItem(Root + "Apply...", false, 2001)]
        static void Apply() => PatchManagerWindow.Open(SelectedPath);

        [MenuItem(Root + "Open README", true)]
        static bool ValidateReadme() => IsPatch(SelectedPath) && PatchReadme.Has(AssetDatabase.LoadAssetAtPath<FbxPatchAsset>(SelectedPath));

        [MenuItem(Root + "Open README", false, 2002)]
        static void Readme() => PatchReadme.Open(AssetDatabase.LoadAssetAtPath<FbxPatchAsset>(SelectedPath));

        [MenuItem(Root + "Generate Prefabs from This FBX...", true)]
        static bool ValidateGeneratePrefabs() => SelectedPath != null && PrefabGeneratorModel.IsModel(SelectedPath);

        /// <summary>選んだFBXを出力FBXとして、Prefab生成の画面を開く（外部仕様書9.7）。</summary>
        [MenuItem(Root + "Generate Prefabs from This FBX...", false, 2003)]
        static void GeneratePrefabs() => PrefabGeneratorWindow.Open(SelectedPath, null);

        static string[] SelectedPrefabs => Selection.assetGUIDs.Select(AssetDatabase.GUIDToAssetPath).Where(PrefabGeneratorModel.IsPrefab).ToArray();

        [MenuItem(Root + "Generate Prefabs for Another FBX...", true)]
        static bool ValidateGenerateForPrefabs() => SelectedPrefabs.Length > 0;

        /// <summary>選んだPrefabを入れて、Prefab生成の画面を開く（外部仕様書9.7）。出力FBXは画面で指定する。</summary>
        [MenuItem(Root + "Generate Prefabs for Another FBX...", false, 2004)]
        static void GenerateForPrefabs() => PrefabGeneratorWindow.Open(null, SelectedPrefabs);

        [MenuItem(Root + "Patch Manager", false, 2020)]
        static void Manager() => PatchManagerWindow.Open();
    }
}
