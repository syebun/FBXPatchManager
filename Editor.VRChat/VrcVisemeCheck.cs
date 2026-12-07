using System.Collections.Generic;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Prefabs;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.VRChat
{
    /// <summary>リップシンク（Viseme）のブレンドシェイプ名が、出力のメッシュにあるかを調べる。名前で持つため付け直しは不要。</summary>
    [FpmOrder(100)]
    public sealed class VrcVisemeCheck : IReportCheck
    {
        public void Check(PrefabGenerationContext context, GameObject root, PrefabReport report)
        {
            foreach (var descriptor in VrcComponents.FindAll(root, VrcComponents.AvatarDescriptor))
            {
                var so = new SerializedObject(descriptor);
                var smr = so.FindProperty("VisemeSkinnedMesh")?.objectReferenceValue as SkinnedMeshRenderer;
                var names = so.FindProperty("VisemeBlendShapes");
                if (smr == null || smr.sharedMesh == null || names == null || !names.isArray) continue;

                var missing = new List<string>();
                for (var i = 0; i < names.arraySize; i++)
                {
                    var name = names.GetArrayElementAtIndex(i).stringValue;
                    if (!string.IsNullOrEmpty(name) && smr.sharedMesh.GetBlendShapeIndex(name) < 0) missing.Add(name);
                }
                if (missing.Count > 0)
                    report.Warn(FpmWarningCode.W07BlendShapeOrderChanged, L.Tr("report.visemeMissing", string.Join(", ", missing)));
            }
        }
    }
}
