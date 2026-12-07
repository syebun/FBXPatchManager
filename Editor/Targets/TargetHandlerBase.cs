using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Logging;
using UnityEditor;

namespace Syebun.FbxPatchManager.Targets
{
    /// <summary>
    /// ターゲット種別の共通処理。importOverrides（インポーターのプロパティパス → 値）を
    /// SerializedObject経由で書き込み、再インポートする。
    /// </summary>
    public abstract class TargetHandlerBase : ITargetHandler
    {
        public abstract string Type { get; }
        public abstract bool SupportsPrefabGeneration { get; }
        public abstract IReadOnlyCollection<string> GetCandidateExtensions(PatchTarget target);

        public virtual void AfterImport(string assetPath, PatchTarget target, OperationResult result)
        {
            if (target.ImportOverrides == null || target.ImportOverrides.Count == 0) return;
            var importer = AssetImporter.GetAtPath(assetPath);
            if (importer == null) return;

            var so = new SerializedObject(importer);
            var changed = false;
            foreach (var pair in target.ImportOverrides)
            {
                var property = so.FindProperty(pair.Key);
                if (property == null)
                {
                    FpmLog.Warn($"importOverrides: property not found: {pair.Key}");
                    continue;
                }
                changed |= Assign(property, pair.Value);
            }
            if (!changed) return;
            so.ApplyModifiedPropertiesWithoutUndo();
            importer.SaveAndReimport();
        }

        static bool Assign(SerializedProperty property, JToken value)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Boolean:
                    property.boolValue = value.Value<bool>();
                    return true;
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.Enum:
                    if (property.propertyType == SerializedPropertyType.Enum) property.enumValueIndex = value.Value<int>();
                    else property.longValue = value.Value<long>();
                    return true;
                case SerializedPropertyType.Float:
                    property.doubleValue = value.Value<double>();
                    return true;
                case SerializedPropertyType.String:
                    property.stringValue = value.Value<string>();
                    return true;
                default:
                    FpmLog.Warn($"importOverrides: unsupported property type {property.propertyType}: {property.propertyPath}");
                    return false;
            }
        }
    }
}
