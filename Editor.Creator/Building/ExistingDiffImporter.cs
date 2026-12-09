using System.IO;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.HPatch;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Logging;
using Syebun.FbxPatchManager.Services;
using UnityEditor;

namespace Syebun.FbxPatchManager.Creator.Building
{
    /// <summary>
    /// COCOToolsなどで作った既存の差分を、ベース（元FBX）からビルドする版への差分として取り込む（外部仕様書7.5・内部設計書9.3）。
    /// HDIFFSF20であることを確かめ、試し当てで出力が改変ファイルと一致したものだけを登録する。
    /// </summary>
    public static class ExistingDiffImporter
    {
        public static void Import(PatchProject project, BaseInfo baseInfo, string diffPath, PatchEngine engine)
        {
            using (var s = File.OpenRead(diffPath))
            {
                var tag = HDiffSf20Header.ReadTypeTag(s);
                if (tag != HDiffSf20Header.Tag)
                    throw new FpmException(FpmErrorCode.E07ManifestInvalid, L.Tr("creator.import.notSf20", tag));
            }

            // 差分は、ビルドする版（既定は最新版）の改変FBXを作るものとして照合する。
            var version = project.BuildTarget() ?? throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.noVersion"));
            var modified = CreatorPaths.Resolve(version.modifiedPath);
            var basePath = CreatorPaths.Resolve(baseInfo.path);
            if (modified == null || !File.Exists(modified))
                throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.missingModified", $"{PatchVersions.Display(version.version)}: {version.modifiedPath}"));
            if (basePath == null || !File.Exists(basePath)) throw new FpmException(FpmErrorCode.E01BaseNotFound, baseInfo.path);

            var temp = FpmPaths.CreateTempDirectory();
            try
            {
                var output = Path.Combine(temp, "out.bin");
                try
                {
                    engine.ApplyFile(basePath, diffPath, output);
                }
                catch (FpmException e)
                {
                    throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, $"{baseInfo.label}: {e.ShortCode} {e.Detail}", e);
                }
                if (!Sha256Hasher.Equal(Sha256Hasher.ComputeFile(output), Sha256Hasher.ComputeFile(modified)))
                    throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.verifyMismatch", baseInfo.label));

                var diffSha = Sha256Hasher.ComputeFile(diffPath);
                var folder = ReleaseArchive.ImportedFolder(project.Id);
                Directory.CreateDirectory(folder);
                var stored = Path.Combine(folder, $"{CreatorPaths.Ascii(baseInfo.label)}_{diffSha.Substring(0, 8)}.hdiff");
                File.Copy(diffPath, stored, true);

                baseInfo.importedDiffPath = CreatorPaths.ToStored(stored);
                baseInfo.importedDiffSha256 = diffSha;
                EditorUtility.SetDirty(project);
                AssetDatabase.SaveAssetIfDirty(project);
                FpmLog.Info($"imported existing diff for {baseInfo.label}: {FpmPaths.ToProjectRelative(stored)}");
            }
            finally
            {
                try
                {
                    Directory.Delete(temp, true);
                }
                catch (IOException)
                {
                }
            }
        }
    }
}
