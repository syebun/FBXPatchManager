using System.IO;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Importing;
using Syebun.FbxPatchManager.Services;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.UI
{
    /// <summary>
    /// パッチのREADME。同梱のREADMEは一時フォルダに書き出して既定のアプリで開き、
    /// WebのREADME（マニフェストのreadmeUrl）はブラウザで開く。どちらか片方だけのパッチもある。
    /// </summary>
    public static class PatchReadme
    {
        /// <summary>同梱のREADMEか、WebのREADMEがある。</summary>
        public static bool Has(FbxPatchAsset asset) => HasFile(asset) || HasUrl(asset);

        public static bool HasFile(FbxPatchAsset asset) => asset != null && !string.IsNullOrEmpty(asset.Readme);

        public static bool HasUrl(FbxPatchAsset asset) => Url(asset) != null;

        /// <summary>開いてよいWebのREADMEのURL。ない・開けない形式ならnull。</summary>
        public static string Url(FbxPatchAsset asset) => asset == null ? null : WebLink.Normalize(asset.Manifest?.ReadmeUrl);

        /// <summary>同梱のREADMEを開く。なければWebのREADMEを開く。</summary>
        public static void Open(FbxPatchAsset asset)
        {
            if (HasFile(asset)) OpenFile(asset);
            else OpenUrl(asset);
        }

        public static void OpenFile(FbxPatchAsset asset)
        {
            if (!HasFile(asset)) return;
            var dir = Path.Combine(FpmPaths.TempRoot, "readme");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, FpmPaths.Sanitize($"{asset.PatchId}_{asset.Version}") + ".txt");
            File.WriteAllText(file, asset.Readme);
            EditorUtility.OpenWithDefaultApp(file);
        }

        /// <summary>WebのREADMEをブラウザで開く（http / https のときだけ）。</summary>
        public static void OpenUrl(FbxPatchAsset asset)
        {
            var url = Url(asset);
            if (url != null) Application.OpenURL(url);
        }
    }
}
