using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Prefabs;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.VRChat
{
    /// <summary>
    /// 生成PrefabのBlueprint ID（PipelineManager.blueprintId）を空にする（外部仕様書9.4）。
    /// 元Prefabと同じアバターへの誤った上書きアップロードを防ぐ。設定で引き継ぐこともできる。
    /// </summary>
    [FpmOrder(0)]
    public sealed class VrcBlueprintIdFixup : IPrefabFixup
    {
        public void Capture(PrefabGenerationContext context, GameObject root)
        {
        }

        public void Apply(PrefabGenerationContext context, GameObject root, PrefabReport report)
        {
            if (!context.Request.ClearBlueprintId) return;
            foreach (var pm in VrcComponents.FindAll(root, VrcComponents.PipelineManager))
            {
                var so = new SerializedObject(pm);
                var id = so.FindProperty("blueprintId");
                if (id == null || string.IsNullOrEmpty(id.stringValue)) continue;
                var old = id.stringValue;
                id.stringValue = "";
                so.ApplyModifiedPropertiesWithoutUndo();
                report.Notes.Add(L.Tr("report.blueprintCleared", HierarchyPaths.Display(HierarchyPaths.Of(pm.transform, root.transform)), old));
            }
        }
    }
}
