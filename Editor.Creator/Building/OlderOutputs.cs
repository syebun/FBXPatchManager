using System.Collections.Generic;
using System.IO;
using System.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.ImageDiff;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Logging;

namespace Syebun.FbxPatchManager.Creator.Building
{
    /// <summary>
    /// 古い版の出力ファイルを集める。
    /// ・従来の方式でビルドした版（と、まだビルドしていない版）：改変ファイルそのもの
    /// ・画像専用の差分でビルドした版：改変ファイルから、記録した条件で作り直したPNG
    /// 用意できなければ、ビルド時の記録を履歴だけに使う。
    /// </summary>
    static class OlderOutputs
    {
        public static List<OlderOutput> Collect(BuildContext c)
        {
            var result = new List<OlderOutput>();
            foreach (var v in c.Project.OlderThan(c.Version))
            {
                var label = PatchVersions.Display(v.version);
                var output = new OlderOutput { Version = v };
                var note = "build.previousMissing";
                var file = CreatorPaths.Resolve(v.modifiedPath);
                if (file != null && File.Exists(file))
                {
                    var sha = Sha256Hasher.ComputeFile(file);
                    var changed = v.IsBuilt && !Sha256Hasher.Equal(BuildContext.SourceShaAtBuild(v), sha);
                    if (changed) c.Confirm(FpmWarningCode.B02VersionContentChanged, L.Tr("build.sameVersionDifferent", label));
                    if (!v.builtImage.IsUsed)
                    {
                        output.FullPath = file;
                        output.Size = new FileInfo(file).Length;
                        output.Sha256 = sha;
                    }
                    else if (!Recreate(c, output, file, changed, Path.Combine(c.Temp, $"older{result.Count}.png")))
                    {
                        note = "build.previousNotReproducible";
                    }
                }

                if (output.FullPath == null)
                {
                    if (!v.IsBuilt)
                    {
                        c.Result.Notes.Add(L.Tr("build.previousSkipped", label));
                        continue;
                    }
                    output.Size = v.builtOutputSize;
                    output.Sha256 = v.builtOutputSha256;
                    c.Result.Notes.Add(L.Tr(note, label));
                }
                result.Add(output);
            }
            return result;
        }

        /// <summary>画像専用の差分でビルドした版の出力を作り直す。作り直せなければfalse。</summary>
        static bool Recreate(BuildContext c, OlderOutput older, string modified, bool changed, string path)
        {
            var v = older.Version;
            var recipe = v.builtImage;
            if (!PngWriter.Supports(recipe.pngWriter)) return false;
            string reference = null;
            if (recipe.tolerance > 0)
            {
                // 小さな差を合わせた相手の元ファイルが、いまも登録されていること。
                reference = c.Project.bases.Select(b => CreatorPaths.Resolve(b.path))
                    .FirstOrDefault(f => f != null && File.Exists(f) && Sha256Hasher.Equal(Sha256Hasher.ComputeFile(f), recipe.referenceSha256));
                if (reference == null) return false;
            }
            try
            {
                var progress = c.Progress(L.Tr("build.progress.older", PatchVersions.Display(v.version)), 0.02f, 0.03f);
                using (var output = ImageOutput.Create(modified, recipe, reference, path, progress, c.Token))
                {
                    if (!changed && !Sha256Hasher.Equal(output.Sha256, v.builtOutputSha256)) return false;
                    older.FullPath = output.FullPath;
                    older.Size = output.Size;
                    older.Sha256 = output.Sha256;
                    return true;
                }
            }
            catch (PngException e)
            {
                FpmLog.Warn($"cannot recreate the output of {v.version}: {e.Message}");
                return false;
            }
        }
    }
}
