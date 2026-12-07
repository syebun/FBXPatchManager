using System.Collections.Generic;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Localization;
using UnityEngine;

namespace Syebun.FbxPatchManager.Prefabs.Checks
{
    /// <summary>
    /// サブメッシュ（マテリアル枠）が増えたレンダラーを知らせる。増えた枠はDefault-Materialのままになりやすい（内部設計書8.7）。
    /// </summary>
    [FpmOrder(10)]
    public sealed class MaterialSlotCheck : IReportCheck
    {
        public void Check(PrefabGenerationContext context, GameObject root, PrefabReport report)
        {
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                var path = HierarchyPaths.Of(renderer.transform, root.transform);
                var mesh = RendererSnapshot.MeshOf(renderer);
                if (mesh == null) continue;
                context.RenderersBefore.TryGetValue(path, out var before);
                if (before == null || before.Mesh == mesh) continue;
                if (mesh.subMeshCount == before.SubMeshCount) continue;

                var materials = renderer.sharedMaterials;
                var slots = new List<string>();
                for (var i = before.SubMeshCount; i < mesh.subMeshCount; i++)
                {
                    var m = i < materials.Length ? materials[i] : null;
                    slots.Add($"{i}:{(m != null ? m.name : "None")}");
                }
                report.Notes.Add(L.Tr("report.materialSlots", path, before.SubMeshCount, mesh.subMeshCount, string.Join(", ", slots)));
            }
        }
    }
}
