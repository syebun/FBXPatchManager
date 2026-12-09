using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;

namespace Syebun.FbxPatchManager.UI
{
    /// <summary>
    /// 画面の再描画ごとにファイルの有無や大きさを調べると重くなるため、結果を短い間だけ使い回す。
    /// プロジェクトに変更があったら（projectChanged）すぐに捨てる。プロジェクト外のファイルは時間で確かめ直す。
    /// </summary>
    public static class FileStatCache
    {
        const double LifetimeSeconds = 2.0;

        struct Entry
        {
            public bool Exists;
            public long Length;
            public double CheckedAt;
        }

        static readonly Dictionary<string, Entry> Entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        [InitializeOnLoadMethod]
        static void Init() => EditorApplication.projectChanged += Clear;

        public static void Clear() => Entries.Clear();

        public static bool Exists(string fullPath) => Get(fullPath).Exists;

        /// <summary>大きさ（バイト）。なければ-1。</summary>
        public static long Length(string fullPath)
        {
            var e = Get(fullPath);
            return e.Exists ? e.Length : -1;
        }

        static Entry Get(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return default;
            var now = EditorApplication.timeSinceStartup;
            if (Entries.TryGetValue(fullPath, out var e) && now - e.CheckedAt < LifetimeSeconds) return e;
            try
            {
                var info = new FileInfo(fullPath);
                e = new Entry { Exists = info.Exists, Length = info.Exists ? info.Length : 0, CheckedAt = now };
            }
            catch (Exception)
            {
                e = new Entry { Exists = false, CheckedAt = now };
            }
            Entries[fullPath] = e;
            return e;
        }
    }
}
