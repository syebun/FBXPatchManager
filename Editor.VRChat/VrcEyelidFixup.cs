using System.Collections.Generic;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Prefabs;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.VRChat
{
    /// <summary>
    /// アイトラッキングの瞼設定（eyelidsBlendshapes）は、ブレンドシェイプを番号で持つ。差し替え前に番号を名前に直して控え、
    /// 差し替え後に新しいメッシュの番号へ付け直す（内部設計書8.6）。名前が見つからなければ未設定（-1）にしてW07に載せる。
    /// </summary>
    [FpmOrder(10)]
    public sealed class VrcEyelidFixup : IPrefabFixup
    {
        const string StateKey = "vrc.eyelids";
        const string IndicesPath = "customEyeLookSettings.eyelidsBlendshapes";
        const string MeshPath = "customEyeLookSettings.eyelidsSkinnedMesh";

        sealed class Captured
        {
            public Component Descriptor;
            public string[] Names;
            public int[] Indices;
        }

        public void Capture(PrefabGenerationContext context, GameObject root)
        {
            var list = new List<Captured>();
            foreach (var descriptor in VrcComponents.FindAll(root, VrcComponents.AvatarDescriptor))
            {
                var so = new SerializedObject(descriptor);
                var indices = so.FindProperty(IndicesPath);
                var smr = so.FindProperty(MeshPath)?.objectReferenceValue as SkinnedMeshRenderer;
                if (indices == null || !indices.isArray || indices.arraySize == 0 || smr == null || smr.sharedMesh == null) continue;

                var captured = new Captured { Descriptor = descriptor, Names = new string[indices.arraySize], Indices = new int[indices.arraySize] };
                for (var i = 0; i < indices.arraySize; i++)
                {
                    var index = indices.GetArrayElementAtIndex(i).intValue;
                    captured.Indices[i] = index;
                    captured.Names[i] = index >= 0 && index < smr.sharedMesh.blendShapeCount ? smr.sharedMesh.GetBlendShapeName(index) : null;
                }
                list.Add(captured);
            }
            context.State[StateKey] = list;
        }

        public void Apply(PrefabGenerationContext context, GameObject root, PrefabReport report)
        {
            if (!context.Request.FixBlendShapeIndices) return;
            if (!context.State.TryGetValue(StateKey, out var value) || !(value is List<Captured> list)) return;

            foreach (var captured in list)
            {
                if (captured.Descriptor == null) continue;
                var so = new SerializedObject(captured.Descriptor);
                var indices = so.FindProperty(IndicesPath);
                var smr = so.FindProperty(MeshPath)?.objectReferenceValue as SkinnedMeshRenderer;
                if (indices == null || smr == null || smr.sharedMesh == null) continue;

                var changed = new List<string>();
                for (var i = 0; i < captured.Names.Length && i < indices.arraySize; i++)
                {
                    var name = captured.Names[i];
                    if (name == null) continue; // 未使用（-1）や範囲外はそのまま
                    var newIndex = smr.sharedMesh.GetBlendShapeIndex(name);
                    if (newIndex < 0)
                    {
                        // 番号をそのまま残すと、出力のメッシュでは別のブレンドシェイプを動かしてしまうため、未設定（-1）にする。
                        indices.GetArrayElementAtIndex(i).intValue = -1;
                        changed.Add($"{i}:{name} {captured.Indices[i]}→-1");
                        report.Warn(FpmWarningCode.W07BlendShapeOrderChanged, L.Tr("report.eyelidMissing", i, name));
                        continue;
                    }
                    if (newIndex == captured.Indices[i]) continue;
                    indices.GetArrayElementAtIndex(i).intValue = newIndex;
                    changed.Add($"{i}:{name} {captured.Indices[i]}→{newIndex}");
                }
                if (changed.Count == 0) continue;
                so.ApplyModifiedPropertiesWithoutUndo();
                report.Notes.Add(L.Tr("report.eyelidFixed", string.Join(", ", changed)));
            }
        }
    }
}
