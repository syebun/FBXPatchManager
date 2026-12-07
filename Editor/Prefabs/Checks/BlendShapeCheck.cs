using System.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Localization;
using UnityEngine;

namespace Syebun.FbxPatchManager.Prefabs.Checks
{
    /// <summary>
    /// ブレンドシェイプ名の欠落と並びの変化を知らせる（内部設計書8.7）。欠けた名前を使うアニメーションは効かなくなり、
    /// 並びが変わると番号で持つ設定（瞼など）が別の形状を指す（W07）。
    /// </summary>
    [FpmOrder(20)]
    public sealed class BlendShapeCheck : IReportCheck
    {
        const int MaxNames = 20;

        public void Check(PrefabGenerationContext context, GameObject root, PrefabReport report)
        {
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var path = HierarchyPaths.Of(smr.transform, root.transform);
                var mesh = smr.sharedMesh;
                if (mesh == null || !context.RenderersBefore.TryGetValue(path, out var before) || before.Mesh == mesh) continue;
                if (before.BlendShapeNames.Count == 0) continue;

                var now = Enumerable.Range(0, mesh.blendShapeCount).Select(mesh.GetBlendShapeName).ToList();
                var missing = before.BlendShapeNames.Where(n => !now.Contains(n)).ToList();
                if (missing.Count > 0)
                {
                    var shown = string.Join(", ", missing.Take(MaxNames)) + (missing.Count > MaxNames ? ", ..." : "");
                    report.Notes.Add(L.Tr("report.blendShapesMissing", path, missing.Count, shown));
                }

                var common = System.Math.Min(before.BlendShapeNames.Count, now.Count);
                var firstDiff = -1;
                for (var i = 0; i < common; i++)
                {
                    if (before.BlendShapeNames[i] == now[i]) continue;
                    firstDiff = i;
                    break;
                }
                if (firstDiff >= 0)
                    report.Warn(FpmWarningCode.W07BlendShapeOrderChanged,
                        L.Tr("report.blendShapeOrder", path, firstDiff, before.BlendShapeNames.Count, now.Count));
            }
        }
    }
}
