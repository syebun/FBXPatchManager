using System.IO;
using Syebun.FbxPatchManager.Services;

namespace Syebun.FbxPatchManager.Creator.Building
{
    /// <summary>
    /// 配布者側の保管場所（FBXPatchArchive/{id}/）。取り込んだ既存差分を imported/ に置く。
    /// 各版の改変FBXはパッチプロジェクトで直接指定するため、ここには保管しない。
    /// </summary>
    public static class ReleaseArchive
    {
        public static string ImportedFolder(string id) =>
            Path.Combine(FpmPaths.ArchiveRoot, FpmPaths.Sanitize(id), "imported");
    }
}
