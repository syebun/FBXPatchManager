using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Syebun.FbxPatchManager.Applying;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Detection;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Core.Package;
using Syebun.FbxPatchManager.Creator;
using Syebun.FbxPatchManager.Creator.Building;
using Syebun.FbxPatchManager.Creator.DiffCreation;
using Syebun.FbxPatchManager.Services;
using Syebun.FbxPatchManager.Importing;
using Syebun.FbxPatchManager.Core.State;
using Syebun.FbxPatchManager.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>
    /// 配布者ビルドの結合テスト（M3）。自作のテクスチャ（PNG）を元ファイルと改変ファイルにして、
    /// ビルド → 別ファイル出力での適用 → 版を上げた更新、までを通す。差分の作成には hdiffz.dll が要る（なければ無視）。
    /// </summary>
    public class BuilderTests
    {
        sealed class AlwaysContinue : IBuildInteraction
        {
            public readonly bool Answer;
            public readonly List<FpmWarningCode> Asked = new List<FpmWarningCode>();

            public AlwaysContinue(bool answer = true) => Answer = answer;

            public bool Progress(string message, float progress) => false;

            public bool ConfirmWarning(FpmWarningCode code, string detail)
            {
                Asked.Add(code);
                return Answer;
            }
        }

        TestAssets _assets;
        string _id;
        string _buildFolder;

        [SetUp]
        public void SetUp()
        {
            _assets = new TestAssets();
            // 表示名がIDを兼ねるため、テストごとに別の表示名にする。
            _id = "FPM test " + Path.GetRandomFileName().Replace(".", "");
            _buildFolder = Path.Combine(FpmPaths.TempRoot, "test-builds", _id);
        }

        [TearDown]
        public void TearDown()
        {
            _assets.Dispose();
            var archive = Path.Combine(FpmPaths.ArchiveRoot, _id);
            if (Directory.Exists(archive)) Directory.Delete(archive, true);
            if (Directory.Exists(_buildFolder)) Directory.Delete(_buildFolder, true);
            var store = FpmServices.Records;
            store.Reload();
            foreach (var r in store.Records.Where(r => r.PatchId == _id).ToList()) store.Remove(r);
        }

        /// <summary>差分の作成ができること。内蔵の作成処理があるため、hdiffz.dllがない環境でも常に使える。</summary>
        static void RequireCreator()
        {
            var creator = FpmServices.Discover<IDiffCreator>().FirstOrDefault(c => c.IsAvailable(out _));
            Assert.IsNotNull(creator, "no diff creator is available (the built-in one should always be)");
        }

        /// <summary>決まった模様のPNG。seedが違うと一部の画素だけが変わる。</summary>
        static byte[] Png(int seed)
        {
            var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            for (var y = 0; y < 64; y++)
            for (var x = 0; x < 64; x++)
            {
                var changed = seed > 0 && x < 8 * seed && y < 8;
                tex.SetPixel(x, y, new Color((x * 4 % 256) / 255f, (y * 4 % 256) / 255f, changed ? 1f : 0.25f, 1f));
            }
            var bytes = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);
            return bytes;
        }

        string WriteAsset(string name, byte[] data)
        {
            File.WriteAllBytes(_assets.Full(name), data);
            var path = _assets.Path_(name);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            return path;
        }

        PatchProject CreateProject(string basePath, string modifiedPath)
        {
            var p = ScriptableObject.CreateInstance<PatchProject>();
            p.displayName = _id;
            p.versions.Add(new VersionInfo { version = "1.0.0", modifiedPath = modifiedPath });
            p.defaultMode = ApplyModes.Separate;
            p.buildFolder = _buildFolder;
            p.sizeWarningRatio = 1f;
            p.target.type = TargetTypes.Texture;
            p.target.key = "tex";
            p.target.outputFileName = "tex_mod.png";
            // ここでは従来の方式（出力＝改変ファイルそのもの）を確かめる。画像専用の差分はImageDiffBuildTestsで見る。
            p.target.imageDiff = false;
            p.bases.Add(new BaseInfo { label = "Ver1.0", path = basePath, hintPath = basePath, hintFileName = Path.GetFileName(basePath) });
            AssetDatabase.CreateAsset(p, _assets.Path_("project.asset"));
            return p;
        }

        [Test]
        public void ParseOptions_RequiresSingleStreamAndZstd()
        {
            Assert.AreEqual(4, PatchBuilder.ParseOptions("-m-6 -SD -c-zstd-21-24  -d").Count);
            var e = Assert.Throws<FpmException>(() => PatchBuilder.ParseOptions("-m-6 -c-zstd-21-24"));
            Assert.AreEqual(FpmErrorCode.B01BuildVerifyFailed, e.Code);
            Assert.Throws<FpmException>(() => PatchBuilder.ParseOptions("-m-6 -SD -c-lzma2-9"));
            Assert.AreEqual(2, PatchBuilder.ParseOptions("-SD -m-1").Count);
        }

        [Test]
        public void BuildApplyAndUpdate_Texture()
        {
            RequireCreator();
            var basePath = WriteAsset("base.png", Png(0));
            var importer = (TextureImporter)AssetImporter.GetAtPath(basePath);
            importer.maxTextureSize = 256;
            importer.sRGBTexture = false;
            importer.SaveAndReimport();
            var mod1 = _assets.Full("mod1.bin");
            File.WriteAllBytes(mod1, Png(2));
            var project = CreateProject(basePath, mod1);
            var ui = new AlwaysContinue();

            // v1.0.0
            var r1 = PatchBuilder.CreateDefault().Build(project, ui);
            Assert.IsTrue(File.Exists(r1.PackagePath));
            Assert.AreEqual(1, r1.Diffs.Count);
            Assert.IsTrue(project.versions[0].IsBuilt);

            // 適用（別ファイル）：出力が改変ファイルと一致し、インポート設定を引き継ぐ
            var out1 = Apply(r1.PackagePath, basePath);
            Assert.AreEqual(Sha256Hasher.ComputeFile(mod1), Sha256Hasher.ComputeFile(FpmPaths.ToFull(out1)));
            var outImporter = (TextureImporter)AssetImporter.GetAtPath(out1);
            Assert.AreEqual(256, outImporter.maxTextureSize);
            Assert.IsFalse(outImporter.sRGBTexture);

            // ビルド済みの版の改変ファイルを差し替えるとB02の確認：中止すれば何も変わらない
            var mod2 = _assets.Full("mod2.bin");
            File.WriteAllBytes(mod2, Png(4));
            var mod3 = _assets.Full("mod3.bin");
            File.WriteAllBytes(mod3, Png(6));
            project.versions[0].modifiedPath = mod3;
            var cancel = new AlwaysContinue(false);
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("B02"));
            Assert.Throws<OperationCanceledException>(() => PatchBuilder.CreateDefault().Build(project, cancel));
            CollectionAssert.AreEqual(new[] { FpmWarningCode.B02VersionContentChanged }, cancel.Asked);
            Assert.AreEqual(Sha256Hasher.ComputeFile(mod1), project.versions[0].builtOutputSha256);
            // 続行すれば、この版の記録が新しい改変ファイルに置き換わる
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("B02"));
            var rebuilt = PatchBuilder.CreateDefault().Build(project, ui);
            Assert.IsTrue(rebuilt.Warnings.Any(w => w.Code == FpmWarningCode.B02VersionContentChanged));
            Assert.AreEqual(Sha256Hasher.ComputeFile(mod3), project.versions[0].builtOutputSha256);
            project.versions[0].modifiedPath = mod1;
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("B02"));
            PatchBuilder.CreateDefault().Build(project, ui);

            // v1.1.0を追加（最新版がビルド対象）：v1.0.0の改変ファイルもベースになり、historyに1.0.0が入る
            project.versions.Add(new VersionInfo { version = "1.1.0", modifiedPath = mod2, notes = "second" });
            var r2 = PatchBuilder.CreateDefault().Build(project, ui);
            Assert.AreEqual("1.1.0", r2.Version);
            Assert.AreEqual(2, r2.Diffs.Count);
            using (var package = PatchPackage.Open(r2.PackagePath))
            {
                Assert.AreEqual("1.1.0", package.Manifest.Version);
                Assert.AreEqual("second", package.Manifest.ReleaseNotes);
                Assert.AreEqual(2, package.Manifest.Target.Bases.Count);
                Assert.AreEqual(BaseKinds.PreviousOutput, package.Manifest.Target.Bases[1].Kind);
                Assert.AreEqual("v1.0.0", package.Manifest.Target.Bases[1].Label);
                Assert.AreEqual("1.0.0", package.Manifest.History.Single().Version);
            }

            // v1.0.0の出力から更新（同じ出力先を上書き、GUIDは保つ）
            var guid = AssetDatabase.AssetPathToGUID(out1);
            var out2 = Apply(r2.PackagePath, out1, ApplyModes.Overwrite);
            Assert.AreEqual(out1, out2);
            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(out2));
            Assert.AreEqual(Sha256Hasher.ComputeFile(mod2), Sha256Hasher.ComputeFile(FpmPaths.ToFull(out2)));

            // 古い版を選んでビルドし直せる（新しい版はベースにも履歴にも入らない）
            project.buildVersion = "1.0.0";
            var again = PatchBuilder.CreateDefault().Build(project, ui);
            Assert.AreEqual("1.0.0", again.Version);
            Assert.AreEqual(1, again.Diffs.Count);
            project.buildVersion = "";

            // 版番号の重複と、別の版と同じ中身は入力の誤り（B01）
            project.versions.Add(new VersionInfo { version = "1.1.0", modifiedPath = mod2 });
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("B01"));
            Assert.AreEqual(FpmErrorCode.B01BuildVerifyFailed, Assert.Throws<FpmException>(() => PatchBuilder.CreateDefault().Build(project, ui)).Code);
            project.versions[2].version = "1.2.0";
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("B01"));
            Assert.AreEqual(FpmErrorCode.B01BuildVerifyFailed, Assert.Throws<FpmException>(() => PatchBuilder.CreateDefault().Build(project, ui)).Code);
        }

        [Test]
        public void OlderVersionWithoutFile_IsHistoryOnly()
        {
            RequireCreator();
            var basePath = WriteAsset("base.png", Png(0));
            var mod1 = _assets.Full("mod1.bin");
            File.WriteAllBytes(mod1, Png(2));
            var project = CreateProject(basePath, mod1);
            PatchBuilder.CreateDefault().Build(project, new AlwaysContinue());

            var mod2 = _assets.Full("mod2.bin");
            File.WriteAllBytes(mod2, Png(4));
            project.versions.Add(new VersionInfo { version = "2.0.0", modifiedPath = mod2 });
            File.Delete(mod1);
            var r = PatchBuilder.CreateDefault().Build(project, new AlwaysContinue());
            Assert.AreEqual(1, r.Diffs.Count, "no update diff without the file");
            Assert.AreEqual(1, r.Notes.Count);
            using (var package = PatchPackage.Open(r.PackagePath))
                Assert.AreEqual("1.0.0", package.Manifest.History.Single().Version, "history still lists v1.0.0 from the build record");
        }

        /// <summary>内蔵（C#）の差分作成でビルドし、当てた結果が改変ファイルと一致する（hdiffz.dllがあっても内蔵を使う）。</summary>
        [Test]
        public void BuiltInCreator_BuildsAndApplies()
        {
            var basePath = WriteAsset("base.png", Png(0));
            var mod = _assets.Full("mod.bin");
            File.WriteAllBytes(mod, Png(2));
            var project = CreateProject(basePath, mod);
            var builder = new PatchBuilder(new ManagedDiffCreator { ShowProgress = false }, FpmServices.Engine);
            var result = builder.Build(project, new AlwaysContinue());
            Assert.IsTrue(File.Exists(result.PackagePath));
            var output = Apply(result.PackagePath, basePath);
            Assert.AreEqual(Sha256Hasher.ComputeFile(mod), Sha256Hasher.ComputeFile(FpmPaths.ToFull(output)));
        }

        /// <summary>
        /// 更新できる（前の版の出力がある）ときは、パッチの既定が別ファイル出力でも、出力方法の既定を上書きにする。
        /// 利用者が出力方法を選んだら、再検出しても戻さない。
        /// </summary>
        [Test]
        public void UpdateAvailable_DefaultsToOverwrite()
        {
            var basePath = WriteAsset("base.png", Png(0));
            var v1 = _assets.Full("v1.bin");
            var v2 = _assets.Full("v2.bin");
            File.WriteAllBytes(v1, Png(2));
            File.WriteAllBytes(v2, Png(3));
            var project = CreateProject(basePath, v1);
            project.buildFolder = _assets.Path_("builds");
            var builder = new PatchBuilder(new ManagedDiffCreator { ShowProgress = false }, FpmServices.Engine);
            var first = builder.Build(project, new AlwaysContinue());
            Apply(first.PackagePath, basePath);

            project.versions.Add(new VersionInfo { version = "1.1.0", modifiedPath = v2 });
            var second = FpmPaths.ToProjectRelative(builder.Build(project, new AlwaysContinue()).PackagePath);
            var model = ApplyWizardModel.Load(second);
            Assert.AreEqual(ApplyModes.Separate, model.Mode, "patch default");
            model.Detect();
            Assert.AreEqual(TargetState.UpdateAvailable, model.Status.State);
            Assert.AreEqual(ApplyModes.Overwrite, model.Mode, "update defaults to overwrite");

            model.ChooseMode(ApplyModes.Separate);
            model.Detect();
            Assert.AreEqual(ApplyModes.Separate, model.Mode, "user's choice is kept");
        }

        /// <summary>
        /// 同じパスへ別の内容の.fbxpatchを上書きして取り込み直すと、Unityはアセットのオブジェクトを使い回す。
        /// マニフェストの読み直しが古い内容のまま残らないこと（unitypackageでの上書きや、同じ版の再ビルド）。
        /// </summary>
        [Test]
        public void OverwrittenPatch_ManifestIsReloaded()
        {
            var basePath = WriteAsset("base.png", Png(0));
            var mod = _assets.Full("mod.bin");
            File.WriteAllBytes(mod, Png(2));
            var project = CreateProject(basePath, mod);
            project.buildFolder = _assets.Path_("builds");
            project.versions[0].notes = "first";
            var builder = new PatchBuilder(new ManagedDiffCreator { ShowProgress = false }, FpmServices.Engine);
            var path = FpmPaths.ToProjectRelative(builder.Build(project, new AlwaysContinue()).PackagePath);
            var asset = AssetDatabase.LoadAssetAtPath<FbxPatchAsset>(path);
            Assert.IsNotNull(asset, "imported: " + path);
            Assert.AreEqual("first", asset.Manifest.ReleaseNotes);

            project.versions[0].notes = "second";
            File.WriteAllBytes(mod, Png(3));
            Assert.AreEqual(path, FpmPaths.ToProjectRelative(builder.Build(project, new AlwaysContinue()).PackagePath));
            var reloaded = AssetDatabase.LoadAssetAtPath<FbxPatchAsset>(path);
            Assert.AreEqual("second", reloaded.Manifest.ReleaseNotes);
            // Unityが同じオブジェクトを使い回した場合も、古いマニフェストを返さない。
            if (asset != null) Assert.AreEqual("second", asset.Manifest.ReleaseNotes);
        }

        /// <summary>
        /// バージョンラベルは自由な文字列で、新旧は版の並びで決まる。マニフェストに並び順（versionOrder）が入り、
        /// 古い版からの更新用差分も並びで選ばれる。
        /// </summary>
        [Test]
        public void VersionLabels_OrderFollowsList()
        {
            var basePath = WriteAsset("base.png", Png(0));
            var older = _assets.Full("older.bin");
            var newer = _assets.Full("newer.bin");
            File.WriteAllBytes(older, Png(2));
            File.WriteAllBytes(newer, Png(3));
            var project = CreateProject(basePath, older);
            project.versions[0].version = "2024夏";
            // 文字の順では「2024冬」が先だが、並びでは後（新しい）。
            project.versions.Add(new VersionInfo { version = "2024冬", modifiedPath = newer });
            Assert.AreEqual("2024夏", project.OlderThan(project.versions[1]).Single().version);

            var result = new PatchBuilder(new ManagedDiffCreator { ShowProgress = false }, FpmServices.Engine).Build(project, new AlwaysContinue());
            Assert.AreEqual("2024冬", result.Version);
            using (var package = PatchPackage.Open(result.PackagePath))
            {
                Assert.AreEqual("2024冬", package.Manifest.Version);
                Assert.AreEqual(2, package.Manifest.VersionOrder);
                Assert.AreEqual("2024夏", package.Manifest.History.Single().Version);
            }
        }

        [Test]
        public void VersionLabels_EmptyIsRejected()
        {
            var basePath = WriteAsset("base.png", Png(0));
            var mod = _assets.Full("mod.bin");
            File.WriteAllBytes(mod, Png(2));
            var project = CreateProject(basePath, mod);
            project.versions[0].version = "  ";
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("B01"));
            var e = Assert.Throws<FpmException>(() => new PatchBuilder(new ManagedDiffCreator { ShowProgress = false }, FpmServices.Engine).Build(project, new AlwaysContinue()));
            Assert.AreEqual(FpmErrorCode.B01BuildVerifyFailed, e.Code);
        }

        /// <summary>
        /// 0.7.1までのプロジェクト（"versions"、SemVerで新旧を決めていた）は、読み込み時にSemVerの順で新しい一覧に移す。
        /// 移した後は、並べ替えた順がそのまま残る。
        /// </summary>
        [Test]
        public void LegacyProject_VersionsAreSortedOnce()
        {
            var path = _assets.Path_("legacy.asset");
            var p = ScriptableObject.CreateInstance<PatchProject>();
            AssetDatabase.CreateAsset(p, path);
            AssetDatabase.SaveAssets();
            // 旧形式のファイルにする（versionListを空に、versionsに版を書く）。
            var full = FpmPaths.ToFull(path);
            var yaml = File.ReadAllText(full);
            yaml = System.Text.RegularExpressions.Regex.Replace(yaml, @"\n  legacyVersions: \[\]",
                "\n  versions:\n  - version: 1.10.0\n  - version: mmd\n  - version: 1.2.0");
            StringAssert.Contains("\n  versions:", yaml, "test setup");
            File.WriteAllText(full, yaml);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var loaded = AssetDatabase.LoadAssetAtPath<PatchProject>(path);
            // SemVerでないラベルは、これまでどおり最も古い扱い。
            CollectionAssert.AreEqual(new[] { "mmd", "1.2.0", "1.10.0" }, loaded.OrderedVersions().Select(v => v.version));

            // 移した後は、並べ替えた順がそのまま残る。
            loaded.versions.Reverse();
            EditorUtility.SetDirty(loaded);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            CollectionAssert.AreEqual(new[] { "1.10.0", "1.2.0", "mmd" }, AssetDatabase.LoadAssetAtPath<PatchProject>(path).OrderedVersions().Select(v => v.version));
        }

        [Test]
        public void ReadmeUrl_IsWrittenToManifest()
        {
            var basePath = WriteAsset("base.png", Png(0));
            var mod = _assets.Full("mod.bin");
            File.WriteAllBytes(mod, Png(2));
            var project = CreateProject(basePath, mod);
            project.readmeUrl = " https://example.com/readme ";
            var result = new PatchBuilder(new ManagedDiffCreator { ShowProgress = false }, FpmServices.Engine).Build(project, new AlwaysContinue());
            using (var package = PatchPackage.Open(result.PackagePath))
                Assert.AreEqual("https://example.com/readme", package.Manifest.ReadmeUrl);
        }

        [Test]
        public void ReadmeUrl_NonHttpIsRejected()
        {
            var basePath = WriteAsset("base.png", Png(0));
            var mod = _assets.Full("mod.bin");
            File.WriteAllBytes(mod, Png(2));
            var project = CreateProject(basePath, mod);
            project.readmeUrl = "file:///C:/readme.txt";
            var builder = new PatchBuilder(new ManagedDiffCreator { ShowProgress = false }, FpmServices.Engine);
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("B01"));
            var e = Assert.Throws<FpmException>(() => builder.Build(project, new AlwaysContinue()));
            Assert.AreEqual(FpmErrorCode.B01BuildVerifyFailed, e.Code);
        }

        [Test]
        public void DefaultOutputFolder_IsNextToProject()
        {
            RequireCreator();
            var basePath = WriteAsset("base.png", Png(0));
            var mod = _assets.Full("mod.bin");
            File.WriteAllBytes(mod, Png(2));
            var project = CreateProject(basePath, mod);
            project.buildFolder = "";
            Assert.AreEqual(FpmPaths.ToFull(_assets.Folder), PatchBuilder.OutputFolder(project));

            var wizardsBefore = Resources.FindObjectsOfTypeAll<UI.PatchManagerWindow>().Length;
            var result = PatchBuilder.CreateDefault().Build(project, new AlwaysContinue());
            var assetPath = FpmPaths.ToProjectRelative(result.PackagePath);
            Assert.AreEqual($"{_assets.Folder}/{_id}_1.0.0.texpatch", assetPath);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Importing.FbxPatchAsset>(assetPath), "imported as a patch asset");
            Assert.AreEqual(wizardsBefore, Resources.FindObjectsOfTypeAll<UI.PatchManagerWindow>().Length, "the patch manager must not open for the creator's own build");
        }

        [Test]
        public void ImportedDiff_IsUsedWithoutCreator()
        {
            RequireCreator();
            var basePath = WriteAsset("base.png", Png(0));
            var mod = _assets.Full("mod.bin");
            File.WriteAllBytes(mod, Png(3));
            var project = CreateProject(basePath, mod);
            var built = PatchBuilder.CreateDefault().Build(project, new AlwaysContinue());

            // ビルドした差分を「既存の差分」として取り込み、差分を作れない状態でビルドし直す
            var diff = _assets.Full("existing.hdiff");
            using (var package = PatchPackage.Open(built.PackagePath))
                package.ExtractDiff(package.Manifest.Target.Bases[0], diff);
            ExistingDiffImporter.Import(project, project.bases[0], diff, FpmServices.Engine);
            Assert.IsNotEmpty(project.bases[0].importedDiffPath);

            // 同じ版をビルドし直す（中身が同じなので可）
            var rebuilt = new PatchBuilder(null, FpmServices.Engine).Build(project, new AlwaysContinue());
            Assert.IsTrue(rebuilt.Diffs.Single().Imported);

            // 合わない差分は取り込めない（B01）：最新版の改変ファイルが別の中身
            var other = _assets.Full("other.bin");
            File.WriteAllBytes(other, Png(1));
            project.versions.Add(new VersionInfo { version = "1.0.1", modifiedPath = other });
            Assert.AreEqual(FpmErrorCode.B01BuildVerifyFailed,
                Assert.Throws<FpmException>(() => ExistingDiffImporter.Import(project, project.bases[0], diff, FpmServices.Engine)).Code);
        }

        string Apply(string packagePath, string sourcePath, string mode = ApplyModes.Separate)
        {
            PatchManifest manifest;
            using (var package = PatchPackage.Open(packagePath)) manifest = package.Manifest;
            var file = FpmServices.CreateCatalog().Find(sourcePath);
            var match = BaseResolver.Classify(manifest, manifest.Target, file, Sha256Hasher.ComputeFile(file.FullPath), true);
            Assert.IsNotNull(match?.Base, "source must match a base");
            var outcome = FpmServices.CreateApplyService().Apply(new ApplyRequest
            {
                PatchFilePath = packagePath,
                Manifest = manifest,
                Target = manifest.Target,
                Source = match,
                Mode = mode,
                OutputFolder = _assets.Folder,
                OutputFileName = manifest.Target.Output.FileName,
                Backup = false,
                ShowProgress = false,
            });
            return outcome.OutputAssetPath;
        }
    }
}
