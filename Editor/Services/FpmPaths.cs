using System;
using System.IO;

namespace Syebun.FbxPatchManager.Services
{
    /// <summary>本ツールが使う保存場所（内部設計書5.3）と、パスの変換。</summary>
    public static class FpmPaths
    {
        public const string PackageName = "jp.syebun.fbx-patch-manager";

        public static string ProjectRoot => Directory.GetParent(UnityEngine.Application.dataPath)?.FullName;

        public static string RecordsFile => Path.Combine(ProjectRoot, "ProjectSettings", "FBXPatchManager", "ApplyRecords.json");
        public static string HashCacheFile => Path.Combine(ProjectRoot, "Library", "FBXPatchManager", "HashCache.json");
        public static string LogDirectory => Path.Combine(ProjectRoot, "Library", "FBXPatchManager", "Logs");
        public static string TempRoot => Path.Combine(ProjectRoot, "Temp", "FBXPatchManager");
        public static string BackupRoot => Path.Combine(ProjectRoot, Settings.FpmProjectSettings.BackupFolder);
        public static string ArchiveRoot => Path.Combine(ProjectRoot, "FBXPatchArchive");
        public const string TestApplyFolder = "Assets/FBXPatchManagerTest";

        /// <summary>Assets/... や Packages/... を絶対パスにする。</summary>
        public static string ToFull(string assetPath) =>
            Path.GetFullPath(Path.Combine(ProjectRoot, assetPath.Replace('\\', '/')));

        /// <summary>プロジェクト内の絶対パスを、プロジェクトからの相対パス（/区切り）にする。</summary>
        public static string ToProjectRelative(string fullPath)
        {
            var root = ProjectRoot.Replace('\\', '/').TrimEnd('/') + "/";
            var p = Path.GetFullPath(fullPath).Replace('\\', '/');
            return p.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? p.Substring(root.Length) : p;
        }

        /// <summary>この操作用の一時フォルダを作る。</summary>
        public static string CreateTempDirectory()
        {
            var dir = Path.Combine(TempRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>ファイル名やフォルダ名に使えない文字を _ に置き換える。</summary>
        public static string Sanitize(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }
    }
}
