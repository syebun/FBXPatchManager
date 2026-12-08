using System;
using System.IO;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Services;

namespace Syebun.FbxPatchManager.Applying
{
    /// <summary>上書き前のバックアップ（FBXPatchBackups/{パッチID}/{日時}/）。Assetsの外なのでUnityには読み込まれない。</summary>
    public static class BackupStore
    {
        /// <returns>プロジェクトからの相対パス</returns>
        /// <param name="subDirectory">同じ名前のファイルを並べて控えるときの下位フォルダ（省略可）</param>
        public static string Backup(string assetPath, string patchId, string expectedSha256, string subDirectory = null)
        {
            var dir = Path.Combine(FpmPaths.BackupRoot, FpmPaths.Sanitize(patchId), DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            if (!string.IsNullOrEmpty(subDirectory)) dir = Path.Combine(dir, subDirectory);
            Directory.CreateDirectory(dir);
            var destination = Path.Combine(dir, Path.GetFileName(assetPath));
            try
            {
                File.Copy(FpmPaths.ToFull(assetPath), destination, true);
            }
            catch (IOException e)
            {
                throw new FpmException(FpmErrorCode.E06FileAccess, "backup failed: " + e.Message, e);
            }

            if (expectedSha256 != null && !Sha256Hasher.Equal(Sha256Hasher.ComputeFile(destination), expectedSha256))
                throw new FpmException(FpmErrorCode.E06FileAccess, "backup verification failed");
            return FpmPaths.ToProjectRelative(destination);
        }

        /// <summary>バックアップの中身をassetPathへ戻す（.metaは触らない）。</summary>
        public static void Restore(string backupPath, string assetPath, string expectedSha256)
        {
            var source = FpmPaths.ToFull(backupPath);
            if (!File.Exists(source)) throw new FpmException(FpmErrorCode.E06FileAccess, "backup not found: " + backupPath);
            if (expectedSha256 != null && !Sha256Hasher.Equal(Sha256Hasher.ComputeFile(source), expectedSha256))
                throw new FpmException(FpmErrorCode.E06FileAccess, "backup content does not match the record");
            try
            {
                File.Copy(source, FpmPaths.ToFull(assetPath), true);
            }
            catch (IOException e)
            {
                throw new FpmException(FpmErrorCode.E06FileAccess, "restore failed: " + e.Message, e);
            }
        }
    }
}
