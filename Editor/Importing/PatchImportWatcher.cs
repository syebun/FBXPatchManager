using System;
using System.Collections.Generic;
using System.IO;
using Syebun.FbxPatchManager.Core.Package;
using Syebun.FbxPatchManager.Settings;
using Syebun.FbxPatchManager.UI;
using UnityEditor;

namespace Syebun.FbxPatchManager.Importing
{
    /// <summary>.fbxpatchの取り込みを検知して適用ウィザードを開く。同じファイルの同じ内容では2回開かない。</summary>
    public sealed class PatchImportWatcher : AssetPostprocessor
    {
        static readonly HashSet<string> Suppressed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>次にそのパスを取り込んだとき、ウィザードを開かない（配布者のビルド出力など）。</summary>
        public static void Suppress(string assetPath) => Suppressed.Add(assetPath);

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] movedTo, string[] movedFrom)
        {
            if (!FpmSettings.AutoOpenWizard || UnityEngine.Application.isBatchMode ||
                EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            foreach (var path in imported)
            {
                if (!path.EndsWith(PatchPackage.Extension, StringComparison.OrdinalIgnoreCase)) continue;
                if (Suppressed.Remove(path)) continue;
                var file = new FileInfo(path);
                if (!file.Exists) continue;
                var key = "jp.syebun.fbx-patch-manager.opened." + AssetDatabase.AssetPathToGUID(path) + "." + file.Length + "." + file.LastWriteTimeUtc.Ticks;
                if (SessionState.GetBool(key, false)) continue;
                SessionState.SetBool(key, true);

                var captured = path;
                EditorApplication.delayCall += () => PatchManagerWindow.Open(captured);
            }
        }
    }
}
