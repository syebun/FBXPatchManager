using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Package;
using UnityEditor.AssetImporters;

namespace Syebun.FbxPatchManager.Importing
{
    /// <summary>パッチを読み込み、FbxPatchAsset（かその派生）をメインオブジェクトにする。不正なパッチも読み込み、エラーを保持する。</summary>
    public abstract class PatchImporter : ScriptedImporter
    {
        /// <summary>メインオブジェクトを作る。型の名前が、Inspectorにファイルの種類として表示される。</summary>
        protected abstract FbxPatchAsset CreateAsset();

        public override void OnImportAsset(AssetImportContext ctx)
        {
            var asset = CreateAsset();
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
