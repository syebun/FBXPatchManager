using System;
using System.IO;
using System.IO.Compression;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.Manifest;

namespace Syebun.FbxPatchManager.Core.Package
{
    /// <summary>パッチ（.fbxpatch・.texpatch。中身はどちらも同じ形式のZIP）を読む。マニフェストを検証し、差分を一時ファイルへ取り出す。</summary>
    public sealed class PatchPackage : IDisposable
    {
        public const string ManifestEntry = "manifest.json";
        /// <summary>FBXのパッチの拡張子。0.9.0まではテクスチャのパッチもこの拡張子だったので、中身がテクスチャでも読む。</summary>
        public const string FbxExtension = ".fbxpatch";
        /// <summary>テクスチャのパッチの拡張子。</summary>
        public const string TextureExtension = ".texpatch";

        /// <summary>ターゲットの種別に合う、パッチの拡張子。</summary>
        public static string ExtensionFor(string targetType) => targetType == TargetTypes.Texture ? TextureExtension : FbxExtension;

        /// <summary>拡張子がパッチのものか。</summary>
        public static bool IsPatchFile(string path) => path != null &&
            (path.EndsWith(FbxExtension, StringComparison.OrdinalIgnoreCase) || path.EndsWith(TextureExtension, StringComparison.OrdinalIgnoreCase));

        readonly FileStream _file;
        readonly ZipArchive _zip;

        public string FilePath { get; }
        public PatchManifest Manifest { get; }
        public string ManifestJson { get; }

        PatchPackage(string path, FileStream file, ZipArchive zip, string json, PatchManifest manifest)
        {
            FilePath = path;
            _file = file;
            _zip = zip;
            ManifestJson = json;
            Manifest = manifest;
        }

        public static PatchPackage Open(string path)
        {
            FileStream file = null;
            ZipArchive zip = null;
            try
            {
                file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                zip = new ZipArchive(file, ZipArchiveMode.Read, true);
                var entry = zip.GetEntry(ManifestEntry)
                            ?? throw new FpmException(FpmErrorCode.E07ManifestInvalid, "manifest.json not found");
                string json;
                using (var reader = new StreamReader(entry.Open())) json = reader.ReadToEnd();
                var manifest = ManifestSerializer.Deserialize(json);

                foreach (var t in manifest.Targets)
                foreach (var b in t.Bases)
                    if (zip.GetEntry(b.Diff.Path) == null)
                        throw new FpmException(FpmErrorCode.E07ManifestInvalid, "diff entry not found: " + b.Diff.Path);

                return new PatchPackage(path, file, zip, json, manifest);
            }
            catch (InvalidDataException e)
            {
                zip?.Dispose();
                file?.Dispose();
                throw new FpmException(FpmErrorCode.E07ManifestInvalid, "not a valid patch (zip): " + e.Message, e);
            }
            catch (IOException e)
            {
                zip?.Dispose();
                file?.Dispose();
                throw new FpmException(FpmErrorCode.E06FileAccess, e.Message, e);
            }
            catch
            {
                zip?.Dispose();
                file?.Dispose();
                throw;
            }
        }

        /// <summary>差分を destinationPath に取り出し、サイズとSHA-256を確かめる。一致しなければE03。</summary>
        public void ExtractDiff(PatchBase patchBase, string destinationPath)
        {
            if (!ManifestSerializer.IsSafeEntryPath(patchBase.Diff.Path))
                throw new FpmException(FpmErrorCode.E07ManifestInvalid, "unsafe diff path: " + patchBase.Diff.Path);
            var entry = _zip.GetEntry(patchBase.Diff.Path)
                        ?? throw new FpmException(FpmErrorCode.E07ManifestInvalid, "diff entry not found: " + patchBase.Diff.Path);
            try
            {
                using (var source = entry.Open())
                using (var destination = new FileStream(destinationPath, FileMode.Create, FileAccess.Write))
                    source.CopyTo(destination);
            }
            catch (InvalidDataException e)
            {
                throw new FpmException(FpmErrorCode.E03DiffCorrupted, e.Message, e);
            }

            var info = new FileInfo(destinationPath);
            if (patchBase.Diff.Size > 0 && info.Length != patchBase.Diff.Size)
                throw new FpmException(FpmErrorCode.E03DiffCorrupted, "diff size mismatch: " + patchBase.Diff.Path);
            var sha = Sha256Hasher.ComputeFile(destinationPath);
            if (!Sha256Hasher.Equal(sha, patchBase.Diff.Sha256))
                throw new FpmException(FpmErrorCode.E03DiffCorrupted, "diff sha256 mismatch: " + patchBase.Diff.Path);
        }

        /// <summary>任意のテキストエントリ（README.mdなど）を読む。なければnull。</summary>
        public string ReadText(string entryPath)
        {
            if (!ManifestSerializer.IsSafeEntryPath(entryPath)) return null;
            var entry = _zip.GetEntry(entryPath);
            if (entry == null) return null;
            using (var reader = new StreamReader(entry.Open())) return reader.ReadToEnd();
        }

        public void Dispose()
        {
            _zip.Dispose();
            _file.Dispose();
        }
    }
}
