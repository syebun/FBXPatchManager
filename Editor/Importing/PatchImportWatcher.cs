using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Syebun.FbxPatchManager.Core.Package;
using Syebun.FbxPatchManager.Settings;
using Syebun.FbxPatchManager.UI;
using UnityEditor;

namespace Syebun.FbxPatchManager.Importing
{
    /// <summary>
    /// .fbxpatchの取り込み・上書き・削除・移動を検知する。
    /// ・変わった.fbxpatchのパスをPatchesChangedで知らせる（パッチ管理などが表示を作り直す）。
    ///   同じパスへの上書きでは、一覧のパスの集まりが変わらないため、これがないと古い内容のまま残る。
    /// ・取り込んだらパッチ管理を開く（設定でオフにできる）。同じファイルの同じ内容では2回開かない。
    /// </summary>
    public sealed class PatchImportWatcher : AssetPostprocessor
    {
        static readonly HashSet<string> Suppressed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// .fbxpatchが取り込まれた（上書きを含む）・削除された・移動したとき、そのパス（移動は前後とも）を知らせる。
        /// 取り込みの処理が終わった後（delayCall）に、まとめて1回呼ぶ。
        /// </summary>
        public static event Action<IReadOnlyCollection<string>> PatchesChanged;

        /// <summary>次にそのパスを取り込んだとき、ウィザードを開かない（配布者のビルド出力など）。</summary>
        public static void Suppress(string assetPath) => Suppressed.Add(assetPath);

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] movedTo, string[] movedFrom)
        {
            NotifyChanged(imported.Concat(deleted).Concat(movedTo).Concat(movedFrom));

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

        static void NotifyChanged(IEnumerable<string> paths)
        {
            var any = false;
            foreach (var p in paths)
                if (p.EndsWith(PatchPackage.Extension, StringComparison.OrdinalIgnoreCase) && Pending.Add(p)) any = true;
            if (!any || Pending.Count == 0) return;
            // 取り込みの途中ではアセットを読み直せないことがあるため、終わってからまとめて知らせる。
            EditorApplication.delayCall -= Flush;
            EditorApplication.delayCall += Flush;
        }

        static void Flush()
        {
            if (Pending.Count == 0) return;
            var changed = Pending.ToList();
            Pending.Clear();
            PatchesChanged?.Invoke(changed);
        }
    }
}
