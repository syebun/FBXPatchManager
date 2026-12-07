using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.Prefabs
{
    /// <summary>
    /// Prefabインスタンスのオーバーライドを、差し替えの前後で比べられる形（パスと型のキー）で控える。
    /// 差し替えでは参照先のオブジェクトが入れ替わるため、オブジェクトそのものではなくキーで比べる。
    /// </summary>
    public sealed class OverrideSnapshot
    {
        /// <summary>"対象のパス|型|プロパティパス"</summary>
        public HashSet<string> Properties { get; } = new HashSet<string>();
        /// <summary>"付いているオブジェクトのパス|型"</summary>
        public HashSet<string> AddedComponents { get; } = new HashSet<string>();
        /// <summary>追加オブジェクトの名前 → 親のパス</summary>
        public Dictionary<string, string> AddedObjects { get; } = new Dictionary<string, string>();

        public static OverrideSnapshot Capture(GameObject instanceRoot)
        {
            var snapshot = new OverrideSnapshot();
            var root = instanceRoot.transform;

            var modifications = PrefabUtility.GetPropertyModifications(instanceRoot) ?? new PropertyModification[0];
            foreach (var m in modifications)
            {
                if (m.target == null) continue;
                snapshot.Properties.Add($"{HierarchyPaths.OfAssetObject(m.target)}|{m.target.GetType().Name}|{m.propertyPath}");
            }

            foreach (var added in PrefabUtility.GetAddedComponents(instanceRoot))
            {
                var c = added.instanceComponent;
                if (c == null) continue;
                snapshot.AddedComponents.Add($"{HierarchyPaths.Of(c.transform, root)}|{c.GetType().Name}");
            }

            foreach (var added in PrefabUtility.GetAddedGameObjects(instanceRoot))
            {
                var go = added.instanceGameObject;
                if (go == null) continue;
                var key = HierarchyPaths.Of(go.transform, root);
                snapshot.AddedObjects[go.name + "#" + key] = HierarchyPaths.Of(go.transform.parent, root);
            }
            return snapshot;
        }

        /// <summary>差し替え後のスナップショットと比べ、引き継げた数・失われたもの・移動したものをレポートに書く。</summary>
        public void CompareWith(OverrideSnapshot after, PrefabReport report)
        {
            report.KeptPropertyOverrides += Properties.Count(after.Properties.Contains);
            report.KeptAddedComponents += AddedComponents.Count(after.AddedComponents.Contains);

            foreach (var lost in Properties.Where(p => !after.Properties.Contains(p)))
                report.LostOverrides.Add(lost.Replace("|", " : "));
            foreach (var lost in AddedComponents.Where(c => !after.AddedComponents.Contains(c)))
                report.LostOverrides.Add(lost.Replace("|", " : ") + " (+)");

            // 追加オブジェクトは名前で照合する（親が変わるとパスも変わるため）。
            var afterByName = after.AddedObjects.Keys.GroupBy(k => k.Substring(0, k.IndexOf('#')))
                .ToDictionary(g => g.Key, g => g.Select(k => after.AddedObjects[k]).ToList());
            foreach (var pair in AddedObjects)
            {
                var name = pair.Key.Substring(0, pair.Key.IndexOf('#'));
                if (!afterByName.TryGetValue(name, out var parents) || parents.Count == 0)
                {
                    report.LostOverrides.Add(pair.Key.Substring(pair.Key.IndexOf('#') + 1) + " (+GameObject)");
                    continue;
                }
                report.KeptAddedObjects++;
                if (!parents.Contains(pair.Value))
                    report.MovedObjects.Add($"{name} : {Display(pair.Value)} → {Display(parents[0])}");
                parents.RemoveAt(0);
            }

            if (report.LostOverrides.Count > 0)
                report.Warn(Core.FpmWarningCode.W05LostOverride, report.LostOverrides.Count.ToString());
        }

        static string Display(string path) => string.IsNullOrEmpty(path) ? "(root)" : path;
    }
}
