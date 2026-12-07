using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Package;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace Syebun.FbxPatchManager.Importing
{
    /// <summary>.fbxpatchを読み込み、FbxPatchAssetをメインオブジェクトにする。不正なパッチも読み込み、エラーを保持する。</summary>
    [ScriptedImporter(1, "fbxpatch")]
    public sealed class FbxPatchImporter : ScriptedImporter
    {
        public override void OnImportAsset(AssetImportContext ctx)
        {
            var asset = ScriptableObject.CreateInstance<FbxPatchAsset>();
            try
            {
                using (var package = PatchPackage.Open(ctx.assetPath))
                {
                    var readme = package.ReadText("README.md") ?? package.ReadText("README.txt");
                    asset.SetManifest(package.ManifestJson, package.Manifest, readme);
                    asset.name = package.Manifest.DisplayName;
                }
            }
            catch (FpmException e)
            {
                asset.SetError(e);
                asset.name = System.IO.Path.GetFileNameWithoutExtension(ctx.assetPath);
                ctx.LogImportWarning($"[FPM] {e.ShortCode}: {e.Detail}");
            }

            ctx.AddObjectToAsset("main", asset);
            ctx.SetMainObject(asset);
        }
    }
}
