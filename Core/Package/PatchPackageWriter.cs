using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Syebun.FbxPatchManager.Core.Manifest;

namespace Syebun.FbxPatchManager.Core.Package
{
    /// <summary>.fbxpatch（ZIP）を書き出す。一時ファイルに書いてから置き換える。</summary>
    public static class PatchPackageWriter
    {
        /// <param name="files">パッケージ内のパス → 取り込む実ファイルのパス（差分、README、LICENSEなど）。</param>
        public static void Write(string outputPath, PatchManifest manifest, IReadOnlyDictionary<string, string> files)
        {
            ManifestSerializer.Validate(manifest);
            var temp = outputPath + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    var manifestEntry = zip.CreateEntry(PatchPackage.ManifestEntry, CompressionLevel.Optimal);
                    using (var writer = new StreamWriter(manifestEntry.Open(), new UTF8Encoding(false)))
                        writer.Write(ManifestSerializer.Serialize(manifest));

                    foreach (var pair in files)
                    {
                        if (!ManifestSerializer.IsSafeEntryPath(pair.Key))
                            throw new FpmException(FpmErrorCode.E07ManifestInvalid, "unsafe entry path: " + pair.Key);
                        // 差分は圧縮済みなので格納のみにする。
                        var entry = zip.CreateEntry(pair.Key, CompressionLevel.NoCompression);
                        using (var destination = entry.Open())
                        using (var source = File.OpenRead(pair.Value))
                            source.CopyTo(destination);
                    }
                }

                if (File.Exists(outputPath)) File.Delete(outputPath);
                File.Move(temp, outputPath);
            }
            catch (IOException e)
            {
                if (File.Exists(temp)) File.Delete(temp);
                throw new FpmException(FpmErrorCode.E06FileAccess, e.Message, e);
            }
        }
    }
}
