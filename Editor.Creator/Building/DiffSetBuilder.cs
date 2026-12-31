using System.Collections.Generic;
using System.IO;
using System.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.HPatch;
using Syebun.FbxPatchManager.Core.ImageDiff;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Creator.DiffCreation;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Logging;

namespace Syebun.FbxPatchManager.Creator.Building
{
    /// <summary>
    /// 全ベース分の差分を作り、利用者と同じ処理で試し当てする。作り方は2つあり、出力ファイルも変わる。
    /// ・従来の方式（HDiffPatch形式）：ファイルのバイト列どうしの差分。出力は改変ファイルそのもの。
    /// ・画像専用（PNGのテクスチャだけ）：画素どうしの差分。出力は改変ファイルを書き直したPNG（ImageOutput）。
    /// </summary>
    sealed class DiffSetBuilder
    {
        /// <summary>画像専用の差分が、出力のこの割合より大きければ、従来の方式でも作ってみて小さい方を使う。</summary>
        const double CompareRatio = 0.1;
        /// <summary>「±1の差を無視する」で無視する差の大きさ。</summary>
        const int TinyDifference = 1;

        readonly IDiffCreator _creator;
        readonly PatchEngine _engine;
        readonly BuildContext _c;

        // 進捗表示のうち、いまの方式に割り当てた範囲。
        float _start, _size;

        public DiffSetBuilder(BuildContext context, IDiffCreator creator, PatchEngine engine)
        {
            _c = context;
            _creator = creator;
            _engine = engine;
            UseProgress(0.1f, 0.75f);
        }

        /// <summary>差分を作る。テクスチャでは、画像専用の方式と従来の方式のうち、合計が小さい方を使う。</summary>
        public DiffSet Create()
        {
            var imported = FindImported();
            DiffSet image = null;
            if (CanUseImageDiff(imported.Count > 0))
            {
                UseProgress(0.1f, 0.65f);
                image = TryCreateImageSet();
            }
            if (image == null)
            {
                UseProgress(0.1f, 0.75f);
                return CreateByteSet(imported);
            }

            // 十分に小さければ、従来の方式とは比べない（比べるだけでも時間がかかるため）。
            if (image.TotalSize <= image.OutputSize * CompareRatio * _c.Bases.Count) return image;
            // 改変ファイルが古い版と同じだと、従来の方式では出力も同じになるので使えない。
            if (_c.Older.Any(o => Sha256Hasher.Equal(o.Sha256, _c.SourceSha256))) return image;
            UseProgress(0.75f, 0.13f);
            DiffSet bytes;
            try
            {
                bytes = CreateByteSet(imported);
            }
            catch (FpmException e)
            {
                FpmLog.Warn("could not compare with the byte diff: " + e.Message);
                return image;
            }
            if (image.TotalSize <= bytes.TotalSize) return image;
            bytes.Notes.Add(L.Tr("build.imageLarger", KiloBytes(image.TotalSize), KiloBytes(bytes.TotalSize)));
            return bytes;
        }

        void UseProgress(float start, float size)
        {
            _start = start;
            _size = size;
        }

        float StartOf(int index) => _start + _size * index / _c.Bases.Count;
        float SizeOfOne => _size / _c.Bases.Count;

        static string KiloBytes(long bytes) => (bytes / 1024.0).ToString("#,0.0") + " KB";

        static void Add(DiffSet set, BuildBase b, string file, bool imported = false, bool image = false) =>
            set.Diffs.Add(new DiffFile { Base = b, FullPath = file, Size = new FileInfo(file).Length, Imported = imported, Image = image });

        // ---- 従来の方式

        DiffSet CreateByteSet(Dictionary<BuildBase, string> imported)
        {
            _c.EnsureNewOutput(_c.SourceSha256);
            var set = new DiffSet { OutputSha256 = _c.SourceSha256, OutputSize = new FileInfo(_c.Modified).Length };
            for (var i = 0; i < _c.Bases.Count; i++)
            {
                var b = _c.Bases[i];
                if (imported.TryGetValue(b, out var existing)) Add(set, b, existing, imported: true);
                else Add(set, b, CreateByteDiff(i, _c.Modified, _c.SourceSha256, $"bytes{i}.hdiff"));
            }
            return set;
        }

        /// <summary>i番目のベースからoutputへの差分を作って試し当てする。戻り値は差分ファイル。</summary>
        string CreateByteDiff(int i, string output, string outputSha, string fileName)
        {
            var b = _c.Bases[i];
            _c.Step(L.Tr("build.progress.diff", b.Label), StartOf(i));
            var reason = "-";
            if (_creator == null || !_creator.IsAvailable(out reason))
                throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.noCreator", b.Label, reason));
            var file = Path.Combine(_c.Temp, fileName);
            _creator.Create(b.FullPath, output, file, _c.Options, _c.Token);
            Verify(i, file, outputSha);
            return file;
        }

        /// <summary>取り込んだ既存差分のうち、試し当てで改変ファイルと一致したもの。</summary>
        Dictionary<BuildBase, string> FindImported()
        {
            var result = new Dictionary<BuildBase, string>();
            for (var i = 0; i < _c.Bases.Count; i++)
            {
                var info = _c.Bases[i].Info;
                if (info == null || string.IsNullOrEmpty(info.importedDiffPath)) continue;
                var path = CreatorPaths.Resolve(info.importedDiffPath);
                if (path == null || !File.Exists(path) || !Sha256Hasher.Equal(Sha256Hasher.ComputeFile(path), info.importedDiffSha256)) continue;
                var file = Path.Combine(_c.Temp, $"imported{i}.hdiff");
                File.Copy(path, file, true);
                try
                {
                    Verify(i, file, _c.SourceSha256);
                    result.Add(_c.Bases[i], file);
                }
                catch (FpmException e)
                {
                    // 改変ファイルが取り込み時から変わった場合など。新しく作り直す。
                    FpmLog.Warn($"imported diff for {_c.Bases[i].Label} no longer matches, recreating: {e.Detail}");
                }
            }
            return result;
        }

        // ---- 画像専用

        bool CanUseImageDiff(bool hasImported)
        {
            if (_c.Project.target.type != TargetTypes.Texture || !_c.Project.target.imageDiff) return false;
            if (!hasImported) return true;
            // 取り込んだ差分は改変ファイルそのものを作るものなので、一緒に使えない。
            _c.Result.Notes.Add(L.Tr("build.imageImported"));
            return false;
        }

        /// <summary>扱えない画像（PNGでない、16bitなど）や、大きさの合う元画像が1つもない場合はnull。</summary>
        DiffSet TryCreateImageSet()
        {
            try
            {
                var size = PngReader.ReadSize(_c.Modified) ?? throw new PngException(Path.GetFileName(_c.Modified) + " is not a PNG", true);
                var usable = new HashSet<BuildBase>(_c.Bases.Where(b => PngReader.ReadSize(b.FullPath) == size));
                var reference = _c.Bases.FirstOrDefault(b => b.Kind == BaseKinds.Original && usable.Contains(b));
                if (reference != null) return CreateImageSet(usable, reference);
                _c.Result.Notes.Add(L.Tr("build.imageNoBase"));
            }
            catch (PngException e)
            {
                FpmLog.Info("image diff is not available: " + e.Message);
                _c.Result.Notes.Add(L.Tr("build.imageUnavailable", e.Message));
            }
            return null;
        }

        /// <param name="usable">画像専用の差分を作れるベース（大きさが同じPNG）。</param>
        /// <param name="reference">小さな差を無視するときに合わせる元画像。</param>
        DiffSet CreateImageSet(HashSet<BuildBase> usable, BuildBase reference)
        {
            var set = new DiffSet { Recipe = new ImageRecipe { pngWriter = PngWriter.CurrentVersion } };
            if (_c.Project.target.ignoreTinyDifferences)
            {
                set.Recipe.tolerance = TinyDifference;
                set.Recipe.referenceSha256 = reference.Sha256;
            }
            using (var output = ImageOutput.Create(_c.Modified, set.Recipe, reference.FullPath, Path.Combine(_c.Temp, "output.png"),
                       _c.Progress(L.Tr("build.progress.imageOutput"), 0.05f, 0.05f), _c.Token))
            {
                _c.EnsureNewOutput(output.Sha256);
                set.OutputSha256 = output.Sha256;
                set.OutputSize = output.Size;
                var share = 100.0 * output.SnappedPixels / ((long)output.Image.Width * output.Image.Height);
                set.Notes.Add(set.Recipe.tolerance > 0
                    ? L.Tr("build.imageSnapped", output.SnappedPixels.ToString("#,0"), share.ToString("0.0"))
                    : L.Tr("build.imageUsed"));
                for (var i = 0; i < _c.Bases.Count; i++)
                {
                    var b = _c.Bases[i];
                    if (usable.Contains(b))
                    {
                        Add(set, b, CreateImageDiff(i, output), image: true);
                        continue;
                    }
                    // 大きさの違う元画像からは、書き直したPNGへの差分を従来の方式で作る。
                    set.Notes.Add(L.Tr("build.imageBaseSkipped", b.Label));
                    Add(set, b, CreateByteDiff(i, output.FullPath, output.Sha256, $"image{i}.hdiff"));
                }
            }
            return set;
        }

        string CreateImageDiff(int i, ImageOutput output)
        {
            var b = _c.Bases[i];
            var file = Path.Combine(_c.Temp, $"image{i}.imgdiff");
            var progress = _c.Progress(L.Tr("build.progress.diff", b.Label), StartOf(i), SizeOfOne * 0.8f);
            using (var original = PngReader.ReadFile(b.FullPath))
                ImageDiffCreator.CreateFile(original, output.Image, file, progress, _c.Token);
            Verify(i, file, output.Sha256);
            return file;
        }

        // ---- 試し当て

        /// <summary>利用者と同じ処理で当て、出力が期待どおりのファイルになることを確かめる（B01）。</summary>
        void Verify(int i, string diffFile, string outputSha)
        {
            var b = _c.Bases[i];
            var progress = _c.Progress(L.Tr("build.progress.verify", b.Label), StartOf(i) + SizeOfOne * 0.8f, SizeOfOne * 0.2f);
            var output = Path.Combine(_c.Temp, "verify.bin");
            try
            {
                _engine.ApplyFile(b.FullPath, diffFile, output, progress, _c.Token);
            }
            catch (FpmException e)
            {
                throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, $"{b.Label}: {e.ShortCode} {e.Detail}", e);
            }
            var sha = Sha256Hasher.ComputeFile(output);
            File.Delete(output);
            if (!Sha256Hasher.Equal(sha, outputSha))
                throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.verifyMismatch", b.Label));
        }
    }
}
