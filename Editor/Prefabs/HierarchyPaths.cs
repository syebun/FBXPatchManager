using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Syebun.FbxPatchManager.Prefabs
{
    /// <summary>ルートからの階層パス（"Armature/Hips/Spine"）。ルート自身は空文字。</summary>
    public static class HierarchyPaths
    {
        public static string Of(Transform t, Transform root)
        {
            if (t == null) return null;
            if (t == root) return "";
            var names = new List<string>();
            for (var cur = t; cur != null && cur != root; cur = cur.parent) names.Add(cur.name);
            names.Reverse();
            return string.Join("/", names);
        }

        /// <summary>アセット内のオブジェクトの、そのアセットのルートからのパス。</summary>
        public static string OfAssetObject(Object obj)
        {
            var t = obj is Component c ? c.transform : obj is GameObject g ? g.transform : null;
            if (t == null) return obj != null ? obj.name : null;
            return Of(t, t.root);
        }

        public static Transform Find(Transform root, string path)
        {
            if (string.IsNullOrEmpty(path)) return root;
            return root.Find(path);
        }

        /// <summary>オブジェクトを表す短い文字列（パス + 型）。</summary>
        public static string Describe(Object obj, Transform root)
        {
            if (obj is Component c) return $"{Display(Of(c.transform, root))} ({c.GetType().Name})";
            if (obj is GameObject g) return Display(Of(g.transform, root));
            return obj != null ? obj.name : "(null)";
        }

        /// <summary>画面やレポートに出すときの表記（ルートは "(root)"）。</summary>
        public static string Display(string path) => string.IsNullOrEmpty(path) ? "(root)" : path;

        public static string Join(string a, string b) => string.IsNullOrEmpty(a) ? b : a + "/" + b;
    }
}
