using System;
using System.Collections.Generic;
using System.Linq;
using Syebun.FbxPatchManager.Applying;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Core.Records;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Logging;
using Syebun.FbxPatchManager.Prefabs.Fixups;
using Syebun.FbxPatchManager.Services;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.Prefabs
{
    /// <summary>
    /// 上書き適用のとき、元FBXを参照しているPrefab（元のPrefabそのもの）に、配布者が指定したマテリアルを設定する。
    /// 上書きではPrefabを生成しないため、マテリアルの差し替えだけをここで行う。
    /// ・FBXを上書きする前にPrepareで、元FBXの既定のマテリアルと各Prefabの差し替え前のマテリアルを控える
    ///   （利用者が変えていたスロットを見分けるため。上書き後は元FBXの既定が分からなくなる）。
    /// ・上書き後にApplyで、変わるPrefabだけを、書き換える直前にバックアップしてから保存する。元に戻すで使う。
    /// </summary>
    public sealed class OverwriteMaterialService
    {
        public sealed class Snapshot
        {
            public string FbxPath;
            public FbxRenderers Original;
            /// <summary>Prefabのパス → 差し替え前のマテリアル。土台のPrefabが先になるよう並べる。</summary>
            public List<KeyValuePair<string, Dictionary<string, MaterialKey[]>>> Prefabs = new List<KeyValuePair<string, Dictionary<string, MaterialKey[]>>>();
        }

        public sealed class Result
        {
            public List<PrefabReport> Reports { get; } = new List<PrefabReport>();
            public List<PrefabBackup> Backups { get; } = new List<PrefabBackup>();
        }

        /// <summary>FBXを上書きする前に呼ぶ。</summary>
        public static Snapshot Prepare(string fbxPath, IEnumerable<string> prefabPaths)
        {
            var snapshot = new Snapshot { FbxPath = fbxPath, Original = FbxRenderers.Load(fbxPath) };
            foreach (var path in OrderByDepth(prefabPaths))
            {
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root != null) snapshot.Prefabs.Add(new KeyValuePair<string, Dictionary<string, MaterialKey[]>>(path, MaterialAssigner.Capture(root)));
            }
            return snapshot;
        }

        /// <summary>
        /// 土台のPrefabを先にする（参照しているPrefabが少ない順）。土台で差し替えた値は上の段に引き継がれるため、
        /// 上の段では同じ値を重ねて書かずに済む。
        /// </summary>
        static IEnumerable<string> OrderByDepth(IEnumerable<string> paths) =>
            paths.Distinct()
                .Select(p => new { Path = p, Depth = AssetDatabase.GetDependencies(p, true).Count(d => d != p && d.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) })
                .OrderBy(x => x.Depth).ThenBy(x => x.Path, StringComparer.Ordinal)
                .Select(x => x.Path);

        /// <summary>FBXを上書きした後に呼ぶ。</summary>
        public static Result Apply(Snapshot snapshot, PatchManifest manifest, IList<MaterialAssignment> map, IList<RenameEntry> renames,
            Func<string, PrefabKind> kindOf = null)
        {
            var result = new Result();
            var output = FbxRenderers.Load(snapshot.FbxPath);
            for (var i = 0; i < snapshot.Prefabs.Count; i++)
            {
                var path = snapshot.Prefabs[i].Key;
                var report = new PrefabReport { SourcePrefabPath = path, Kind = kindOf?.Invoke(path) ?? PrefabKind.None, UpdatedInPlace = true };
                result.Reports.Add(report);
                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(path);
                    if (!MaterialAssigner.Assign(root, map, renames, output, snapshot.Original, snapshot.Prefabs[i].Value, report))
                    {
                        report.GeneratedPrefabPath = path;
                        report.Notes.Add(L.Tr("report.materialNoChange"));
                        continue;
                    }

                    // 書き換える直前の内容を控える（同じ名前のPrefabがあっても混ざらないよう番号のフォルダに分ける）。
                    var backup = BackupStore.Backup(path, manifest.Id, null, "prefabs/" + i);
                    PrefabUtility.SaveAsPrefabAsset(root, path, out var saved);
                    if (!saved) throw new InvalidOperationException("SaveAsPrefabAsset failed");
                    report.GeneratedPrefabPath = path;
                    result.Backups.Add(new PrefabBackup { Path = path, BackupPath = backup, Sha256 = Sha256Hasher.ComputeFile(FpmPaths.ToFull(path)) });
                }
                catch (Exception e) when (!(e is OperationCanceledException))
                {
                    report.Error = e.Message;
                    FpmLog.Error($"material assignment failed: {path}: {e.Message}");
                }
                finally
                {
                    if (root != null) PrefabUtility.UnloadPrefabContents(root);
                }
            }
            return result;
        }

        /// <summary>
        /// 前回の記録のバックアップと今回のものをまとめる。前回からあるPrefabは最初のバックアップを残し（元に戻すと最初の状態に戻る）、
        /// ハッシュだけ今回のものにする。
        /// </summary>
        public static List<PrefabBackup> Merge(IEnumerable<PrefabBackup> previous, IEnumerable<PrefabBackup> current)
        {
            var merged = (previous ?? Enumerable.Empty<PrefabBackup>()).Select(b => new PrefabBackup { Path = b.Path, BackupPath = b.BackupPath, Sha256 = b.Sha256 }).ToList();
            foreach (var c in current)
            {
                var existing = merged.FirstOrDefault(b => string.Equals(b.Path, c.Path, StringComparison.OrdinalIgnoreCase));
                if (existing != null) existing.Sha256 = c.Sha256;
                else merged.Add(c);
            }
            return merged;
        }

        /// <summary>
        /// 元に戻す。書き換えた直後のまま（ハッシュが同じ）のPrefabだけバックアップから戻し、その後で変えられていたものは戻さずに返す。
        /// </summary>
        public static List<string> Restore(IEnumerable<PrefabBackup> backups)
        {
            var skipped = new List<string>();
            foreach (var b in backups ?? Enumerable.Empty<PrefabBackup>())
            {
                var full = FpmPaths.ToFull(b.Path);
                if (!System.IO.File.Exists(full) || !Sha256Hasher.Equal(Sha256Hasher.ComputeFile(full), b.Sha256))
                {
                    skipped.Add(b.Path);
                    FpmLog.Warn("revert: prefab was changed after applying, not restored: " + b.Path);
                    continue;
                }
                BackupStore.Restore(b.BackupPath, b.Path, null);
                AssetDatabase.ImportAsset(b.Path, ImportAssetOptions.ForceUpdate);
            }
            return skipped;
        }
    }
}
