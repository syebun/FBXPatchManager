using System.IO;
using Syebun.FbxPatchManager.Importing;
using Syebun.FbxPatchManager.Services;
using UnityEditor;

namespace Syebun.FbxPatchManager.UI
{
    /// <summary>パッチに同梱されたREADMEを、一時フォルダに書き出して既定のアプリで開く。</summary>
    public static class PatchReadme
    {
        public static bool Has(FbxPatchAsset asset) => asset != null && !string.IsNullOrEmpty(asset.Readme);

        public static void Open(FbxPatchAsset asset)
        {
            if (!Has(asset)) return;
            var dir = Path.Combine(FpmPaths.TempRoot, "readme");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, FpmPaths.Sanitize($"{asset.PatchId}_{asset.Version}") + ".txt");
            File.WriteAllText(file, asset.Readme);
            EditorUtility.OpenWithDefaultApp(file);
        }
    }
}
