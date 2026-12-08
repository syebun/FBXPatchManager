using System.Collections.Generic;
using System.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Localization;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.Prefabs.Fixups
{
    /// <summary>
    /// 配布者が指定したマテリアルを、生成するPrefabのマテリアルスロットに設定する（マニフェストのprefab.materialMap）。
    /// 処理はMaterialAssignerにあり、上書き適用で元のPrefabを書き換えるとき（OverwriteMaterialService）も同じものを使う。
    /// </summary>
    [FpmOrder(0)]
    public sealed class MaterialAssignmentFixup : IPrefabFixup
    {
        const string StateKey = "fpm.materials";

        public void Capture(PrefabGenerationContext context, GameObject root)
        {
            context.State[StateKey] = MaterialAssigner.Capture(root);
        }

        public void Apply(PrefabGenerationContext context, GameObject root, PrefabReport report)
        {
            var map = context.Request.MaterialMap;
            if (map == null || map.Count == 0) return;
            var before = context.State.TryGetValue(StateKey, out var value) ? value as Dictionary<string, MaterialKey[]> : null;
            MaterialAssigner.Assign(root, map, context.Request.RenameMap,
                FbxRenderers.Load(context.Request.OutputAssetPath), FbxRenderers.Load(context.Request.OriginalAssetPath), before, report);
        }
    }

    /// <summary>マテリアルの識別（GlobalObjectId）と名前。FBXの読み込み直しの前後で比べられるよう、参照ではなく文字列で持つ。</summary>
    public readonly struct MaterialKey
    {
        public readonly string Id;
        public readonly string Name;

        public MaterialKey(Material m)
        {
            Id = m == null ? "" : GlobalObjectId.GetGlobalObjectIdSlow(m).ToString();
            Name = m == null ? "None" : m.name;
        }

        public static MaterialKey[] Of(Material[] materials) => materials.Select(m => new MaterialKey(m)).ToArray();
    }

    /// <summary>
    /// マテリアルスロットの差し替え。
    /// ・対象は、出力FBXのメッシュを使うレンダラーだけ。スロットはFBXのルートからのパスと番号、または
    ///   出力FBXがそのスロットに付けているマテリアルの名前で選ぶ。複数の行が同じスロットに当たれば後の行を使う。
    /// ・利用者が元Prefabでそのスロットのマテリアルを変えていた（差し替え前の値が元FBXの既定と違う）場合は、利用者の設定を残す。
    /// ・マテリアルは利用者のプロジェクトにある前提で、GUID → パス → 名前（1つに決まるときだけ）の順で探す。
    ///   見つからなければそのスロットは変えずにW08を出す。
    /// </summary>
    public static class MaterialAssigner
    {
        /// <summary>差し替え前のマテリアル（ルートからのパスごと）を控える。</summary>
        public static Dictionary<string, MaterialKey[]> Capture(GameObject root)
        {
            var before = new Dictionary<string, MaterialKey[]>();
            if (root == null) return before;
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                before[HierarchyPaths.Of(renderer.transform, root.transform)] = MaterialKey.Of(renderer.sharedMaterials);
            return before;
        }

        /// <returns>1つでもスロットを変えたか</returns>
        public static bool Assign(GameObject root, IList<MaterialAssignment> map, IList<RenameEntry> renames,
            FbxRenderers output, FbxRenderers original, Dictionary<string, MaterialKey[]> before, PrefabReport report)
        {
            if (map == null || map.Count == 0 || output == null) return false;
            var resolved = new Dictionary<MaterialAssignment, Material>();
            var matched = new HashSet<MaterialAssignment>();
            var any = false;

            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                var fbx = output.FindByMesh(RendererSnapshot.MeshOf(renderer));
                if (fbx == null) continue;

                var rootPath = HierarchyPaths.Of(renderer.transform, root.transform);
                var userBefore = before != null && before.TryGetValue(rootPath, out var b) ? b : null;
                var originalDefaults = original?.FindByPath(OriginalPathOf(fbx.Path, renames))?.Keys;

                var materials = renderer.sharedMaterials;
                var changed = false;
                for (var slot = 0; slot < materials.Length; slot++)
                {
                    var assignment = Match(map, fbx, slot);
                    if (assignment == null) continue;
                    matched.Add(assignment);

                    if (!resolved.TryGetValue(assignment, out var material))
                    {
                        material = Resolve(assignment.Material);
                        resolved[assignment] = material;
                        if (material == null)
                            report.Warn(FpmWarningCode.W08MaterialNotFound, Describe(assignment.Material));
                    }
                    if (material == null || materials[slot] == material) continue;

                    if (UserChanged(userBefore, originalDefaults, slot))
                    {
                        report.Notes.Add(L.Tr("report.materialKept", HierarchyPaths.Display(rootPath), slot, userBefore[slot].Name, material.name));
                        continue;
                    }
                    report.Notes.Add(L.Tr("report.materialAssigned", HierarchyPaths.Display(rootPath), slot,
                        materials[slot] != null ? materials[slot].name : "None", material.name));
                    materials[slot] = material;
                    changed = true;
                }

                if (!changed) continue;
                renderer.sharedMaterials = materials;
                if (PrefabUtility.IsPartOfPrefabInstance(renderer)) PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                EditorUtility.SetDirty(renderer);
                any = true;
            }

            foreach (var a in map.Where(a => a != null && !matched.Contains(a)))
                report.Notes.Add(L.Tr("report.materialUnmatched", DescribeTarget(a)));
            return any;
        }

        /// <summary>そのスロットに当たる行（後の行が優先）。</summary>
        internal static MaterialAssignment Match(IList<MaterialAssignment> map, FbxRenderers.Entry fbx, int slot)
        {
            MaterialAssignment hit = null;
            foreach (var a in map)
            {
                if (a == null) continue;
                if (!string.IsNullOrWhiteSpace(a.RendererPath) && Normalize(a.RendererPath) != fbx.Path) continue;
                if (a.Slot.HasValue && a.Slot.Value != slot) continue;
                if (!string.IsNullOrWhiteSpace(a.SourceMaterial))
                {
                    var current = slot < fbx.Materials.Length ? fbx.Materials[slot] : null;
                    if (current == null || current.name != a.SourceMaterial.Trim()) continue;
                }
                hit = a;
            }
            return hit;
        }

        /// <summary>利用者が元Prefabでそのスロットを変えていたか（差し替え前の値が元FBXの既定と違う）。</summary>
        static bool UserChanged(MaterialKey[] userBefore, MaterialKey[] originalDefaults, int slot)
        {
            if (userBefore == null || originalDefaults == null) return false;
            if (slot >= userBefore.Length || slot >= originalDefaults.Length) return false;
            return userBefore[slot].Id != originalDefaults[slot].Id;
        }

        /// <summary>名前変更の対応表を逆にたどり、出力FBXでのパスから元FBXでのパスを求める。</summary>
        static string OriginalPathOf(string outputPath, IList<RenameEntry> renames)
        {
            if (renames == null) return outputPath;
            foreach (var r in renames)
                if (r != null && !string.IsNullOrEmpty(r.To) && Normalize(r.To) == outputPath && !string.IsNullOrEmpty(r.From))
                    return Normalize(r.From);
            return outputPath;
        }

        /// <summary>利用者のプロジェクトでマテリアルを探す。GUID → パス → 名前（1つに決まるときだけ）。</summary>
        public static Material Resolve(MaterialReference reference)
        {
            if (reference == null) return null;
            if (!string.IsNullOrWhiteSpace(reference.Guid))
            {
                var byGuid = AssetDatabase.GUIDToAssetPath(reference.Guid.Trim());
                var m = string.IsNullOrEmpty(byGuid) ? null : AssetDatabase.LoadAssetAtPath<Material>(byGuid);
                if (m != null) return m;
            }
            if (!string.IsNullOrWhiteSpace(reference.Path))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(reference.Path.Trim().Replace('\\', '/'));
                if (m != null) return m;
            }
            if (!string.IsNullOrWhiteSpace(reference.Name))
            {
                var name = reference.Name.Trim();
                var candidates = AssetDatabase.FindAssets("t:Material " + name)
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .Where(p => System.IO.Path.GetFileNameWithoutExtension(p) == name)
                    .Distinct()
                    .ToList();
                if (candidates.Count == 1) return AssetDatabase.LoadAssetAtPath<Material>(candidates[0]);
            }
            return null;
        }

        static string Normalize(string path) => (path ?? "").Trim().Replace('\\', '/').Trim('/');

        static string Describe(MaterialReference r) =>
            r == null ? "-" : $"{(string.IsNullOrWhiteSpace(r.Name) ? r.Path : r.Name)} ({r.Path}, guid {r.Guid})";

        static string DescribeTarget(MaterialAssignment a)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(a.RendererPath)) parts.Add(a.Slot.HasValue ? $"{a.RendererPath} [{a.Slot}]" : a.RendererPath);
            if (!string.IsNullOrWhiteSpace(a.SourceMaterial)) parts.Add("\"" + a.SourceMaterial + "\"");
            return string.Join(" / ", parts) + " → " + (a.Material?.Name ?? a.Material?.Path);
        }
    }

    /// <summary>FBXアセットのレンダラー（FBXのルートからのパス、メッシュ、既定のマテリアル）。</summary>
    public sealed class FbxRenderers
    {
        public sealed class Entry
        {
            public string Path;
            public Mesh Mesh;
            public Material[] Materials;
            /// <summary>読み込んだ時点のマテリアルの識別（FBXを上書きした後も比べられる）。</summary>
            public MaterialKey[] Keys;
        }

        readonly List<Entry> _entries = new List<Entry>();

        public static FbxRenderers Load(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return null;
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (root == null) return null;
            var result = new FbxRenderers();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                result._entries.Add(new Entry { Path = HierarchyPaths.Of(r.transform, root.transform), Mesh = RendererSnapshot.MeshOf(r), Materials = r.sharedMaterials, Keys = MaterialKey.Of(r.sharedMaterials) });
            return result;
        }

        public Entry FindByMesh(Mesh mesh) => mesh == null ? null : _entries.FirstOrDefault(e => e.Mesh == mesh);

        public Entry FindByPath(string path) => _entries.FirstOrDefault(e => e.Path == path);
    }
}
