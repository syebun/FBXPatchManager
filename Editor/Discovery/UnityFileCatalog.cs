using System;
using System.Collections.Generic;
using System.IO;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Services;
using UnityEditor;

namespace Syebun.FbxPatchManager.Discovery
{
    /// <summary>AssetDatabaseから候補ファイルを列挙する（Assets/配下のみ）。</summary>
    public sealed class UnityFileCatalog : IFileCatalog
    {
        public IEnumerable<CatalogFile> Enumerate(IReadOnlyCollection<string> extensions)
        {
            var set = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
            foreach (var path in AssetDatabase.GetAllAssetPaths())
            {
                if (!path.StartsWith("Assets/", StringComparison.Ordinal)) continue;
                if (!set.Contains(Path.GetExtension(path))) continue;
                var file = Find(path);
                if (file != null) yield return file;
            }
        }

        public CatalogFile Find(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return null;
            var full = FpmPaths.ToFull(assetPath);
            var info = new FileInfo(full);
            if (!info.Exists) return null;
            return new CatalogFile(assetPath.Replace('\\', '/'), full, info.Length, info.LastWriteTimeUtc);
        }
    }
}
