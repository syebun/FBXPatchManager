using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Syebun.FbxPatchManager.Prefabs
{
    /// <summary>
    /// 元ファイルのサブアセットへの参照を、出力ファイルの同じ型・同じ名前のものへ付け替える（内部設計書8.5）。
    /// 名前で対応が取れず、その型が双方に1つずつしかない場合は、それ同士を対応させる（Avatarなど）。
    /// </summary>
    public static class ReferenceRemapper
    {
        static readonly string[] SkippedProperties =
        {
            "m_CorrespondingSourceObject", "m_PrefabInstance", "m_PrefabAsset", "m_GameObject", "m_Script",
        };

        /// <summary>付け替えを行い、付け替えたものをレポートに書く。対応が取れなかった参照はそのまま残す。</summary>
        public static int Remap(GameObject root, string originalPath, string outputPath, PrefabReport report)
        {
            var map = new SubAssetMap(originalPath, outputPath);
            var count = 0;
            foreach (var (component, so, property) in References(root, originalPath))
            {
                var replacement = map.Find(property.objectReferenceValue);
                if (replacement == null) continue;
                var from = property.objectReferenceValue;
                property.objectReferenceValue = replacement;
                so.ApplyModifiedPropertiesWithoutUndo();
                count++;
                report?.RemappedReferences.Add($"{HierarchyPaths.Describe(component, root.transform)}.{property.propertyPath}: {from.name} → {replacement.name}");
            }
            return count;
        }

        /// <summary>assetPathのアセットを参照しているプロパティの一覧（"パス (型).プロパティ"）。</summary>
        public static List<string> FindReferences(GameObject root, string assetPath)
        {
            return References(root, assetPath)
                .Select(r => $"{HierarchyPaths.Describe(r.component, root.transform)}.{r.property.propertyPath}")
                .ToList();
        }

        static IEnumerable<(Component component, SerializedObject so, SerializedProperty property)> References(GameObject root, string assetPath)
        {
            foreach (var component in root.GetComponentsInChildren<Component>(true))
            {
                if (component == null) continue; // スクリプトが見つからないコンポーネント
                var so = new SerializedObject(component);
                var it = so.GetIterator();
                var enter = true;
                while (it.Next(enter))
                {
                    enter = true;
                    if (it.propertyType == SerializedPropertyType.String)
                    {
                        enter = false;
                        continue;
                    }
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    if (it.depth == 0 && SkippedProperties.Contains(it.name)) continue;
                    var value = it.objectReferenceValue;
                    if (value == null || !AssetDatabase.IsSubAsset(value) && !AssetDatabase.IsMainAsset(value)) continue;
                    if (!string.Equals(AssetDatabase.GetAssetPath(value), assetPath, StringComparison.OrdinalIgnoreCase)) continue;
                    yield return (component, so, it.Copy());
                }
            }
        }

        /// <summary>元ファイルと出力ファイルのサブアセットの対応表。</summary>
        sealed class SubAssetMap
        {
            readonly Dictionary<string, Object> _byKey = new Dictionary<string, Object>();
            readonly Dictionary<Type, List<Object>> _outputByType = new Dictionary<Type, List<Object>>();
            readonly Dictionary<Type, int> _originalCountByType = new Dictionary<Type, int>();

            public SubAssetMap(string originalPath, string outputPath)
            {
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(outputPath))
                {
                    if (o == null) continue;
                    _byKey[Key(o)] = o;
                    if (!_outputByType.TryGetValue(o.GetType(), out var list)) _outputByType[o.GetType()] = list = new List<Object>();
                    list.Add(o);
                }
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(originalPath))
                {
                    if (o == null) continue;
                    _originalCountByType.TryGetValue(o.GetType(), out var n);
                    _originalCountByType[o.GetType()] = n + 1;
                }
            }

            public Object Find(Object original)
            {
                if (_byKey.TryGetValue(Key(original), out var found)) return found;
                if (original is GameObject || original is Component) return null;
                // 名前で見つからない場合：その型が双方に1つだけなら対応させる。
                if (_originalCountByType.TryGetValue(original.GetType(), out var n) && n == 1 &&
                    _outputByType.TryGetValue(original.GetType(), out var list) && list.Count == 1)
                    return list[0];
                return null;
            }

            static string Key(Object o)
            {
                // 階層の中のオブジェクトはパスで、それ以外（Mesh・Avatar・Materialなど）は名前で照合する。
                if (o is GameObject || o is Component) return o.GetType().FullName + "@" + HierarchyPaths.OfAssetObject(o);
                return o.GetType().FullName + ":" + o.name;
            }
        }
    }
}
