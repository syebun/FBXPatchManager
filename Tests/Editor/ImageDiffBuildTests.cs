using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.ImageDiff;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Core.Package;
using Syebun.FbxPatchManager.Creator;
using Syebun.FbxPatchManager.Creator.Building;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Services;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>画像専用の差分でのビルド・適用・更新と、従来の方式に切り替わる条件。</summary>
    public class ImageDiffBuildTests
    {
        const int Width = 128, Height = 96;
        BuildFixture _f;

        [SetUp]
        public void SetUp() => _f = new BuildFixture();

        [TearDown]
        public void TearDown() => _f.Dispose();

        static int Pattern(int x, int y, int c) => c == 3 ? 255 - y : (x * 3 + y * (c + 1) + (x ^ y) % 9) & 255;

        static byte[] Png(Func<int, int, int, int> sample) => TestPng.Encode(Width, Height, TestPng.Rgba, 8, sample);

        /// <summary>四角の中だけを変えた画像。</summary>
        static int Edit(int x, int y, int c, int left, int add) =>
            x >= left && x < left + 30 && y >= 20 && y < 60 && c < 3 ? (Pattern(x, y, c) + add) & 255 : Pattern(x, y, c);

        /// <summary>全体に±1の差が入ったもの。</summary>
        static int Noise(int x, int y, int c, int v)
        {
            var h = (uint)(x * 73856093 ^ y * 19349663 ^ c * 83492791) * 2654435761u >> 16;
            return c < 3 ? Mathf.Clamp(v + (int)(h % 3) - 1, 0, 255) : v;
        }

        static string Sha(string path) => Sha256Hasher.ComputeFile(path);

        static void AssertSamePixels(string expected, string actual)
        {
            using (var a = PngReader.ReadFile(expected))
            using (var b = PngReader.ReadFile(actual))
                Assert.IsTrue(a.SamePixels(b), $"{expected} / {actual}");
        }

        [Test]
        public void BuildApplyAndUpdate()
        {
            var basePath = _f.Asset("base.png", Png(Pattern));
            var mod1 = _f.Hidden("mod1.png", Png((x, y, c) => Edit(x, y, c, 10, 60)));
            var mod2 = _f.Hidden("mod2.png", Png((x, y, c) => Edit(x, y, c, 70, 90)));
            var project = _f.CreateProject(basePath, mod1);
            Assert.IsTrue(project.target.imageDiff, "on by default");
            Assert.IsFalse(project.target.ignoreTinyDifferences, "off by default");

            var first = _f.Build();
            Assert.IsTrue(first.Diffs.Single().Image);
            Assert.Contains(L.Tr("build.imageUsed"), first.Notes);
            Assert.AreNotEqual(Sha(mod1), first.OutputSha256, "the output is a rewritten PNG");
            Assert.AreEqual(Sha(mod1), project.versions[0].builtSourceSha256);
            Assert.AreEqual(PngWriter.CurrentVersion, project.versions[0].builtImage.pngWriter);

            var output = _f.Apply(first.PackagePath, basePath);
            Assert.AreEqual(first.OutputSha256, Sha(FpmPaths.ToFull(output)));
            AssertSamePixels(mod1, FpmPaths.ToFull(output));

            // 新しい版：古い版の出力（作り直したPNG）もベースになり、適用済みのファイルから更新できる。
            project.versions.Add(new VersionInfo { version = "1.1.0", modifiedPath = mod2 });
            var second = _f.Build();
            Assert.AreEqual(2, second.Diffs.Count);
            Assert.IsTrue(second.Diffs.All(d => d.Image));
            using (var package = PatchPackage.Open(second.PackagePath))
            {
                var bases = package.Manifest.Target.Bases;
                Assert.AreEqual(BaseKinds.PreviousOutput, bases[1].Kind);
                Assert.AreEqual(first.OutputSha256, bases[1].Sha256);
                Assert.AreEqual(first.OutputSha256, package.Manifest.History.Single().OutputSha256);
            }
            var updated = _f.Apply(second.PackagePath, output, ApplyModes.Overwrite);
            Assert.AreEqual(output, updated);
            AssertSamePixels(mod2, FpmPaths.ToFull(updated));

            // 同じ中身の版は入力の誤り（B01）
            project.versions.Add(new VersionInfo { version = "1.2.0", modifiedPath = mod2 });
            LogAssert.Expect(LogType.Error, new Regex("B01"));
            Assert.AreEqual(FpmErrorCode.B01BuildVerifyFailed, Assert.Throws<FpmException>(() => _f.Build()).Code);
        }

        [Test]
        public void IgnoreTinyDifferences()
        {
            var basePath = _f.Asset("base.png", Png(Pattern));
            var mod1 = _f.Hidden("mod1.png", Png((x, y, c) => Noise(x, y, c, Edit(x, y, c, 10, 60))));
            var mod2 = _f.Hidden("mod2.png", Png((x, y, c) => Noise(x + 1, y, c, Edit(x, y, c, 70, 90))));
            var project = _f.CreateProject(basePath, mod1);
            var exact = _f.Build();

            // 設定を変えると、改変ファイルが同じでも出力が変わるため、同じ版ならB02で確かめる。やめれば記録は変わらない。
            project.target.ignoreTinyDifferences = true;
            _f.Ui.Answer = false;
            LogAssert.Expect(LogType.Warning, new Regex("B02"));
            Assert.Throws<OperationCanceledException>(() => _f.Build());
            CollectionAssert.AreEqual(new[] { FpmWarningCode.B02VersionContentChanged }, _f.Ui.Asked);
            Assert.AreEqual(exact.OutputSha256, project.versions[0].builtOutputSha256);

            _f.Ui.Answer = true;
            LogAssert.Expect(LogType.Warning, new Regex("B02"));
            var ignored = _f.Build();
            Assert.Less(ignored.Diffs.Single().Size, exact.Diffs.Single().Size / 2);
            Assert.AreEqual(1, project.versions[0].builtImage.tolerance);
            Assert.AreEqual(Sha(FpmPaths.ToFull(basePath)), project.versions[0].builtImage.referenceSha256);

            var output = _f.Apply(ignored.PackagePath, basePath);
            using (var original = PngReader.ReadFile(FpmPaths.ToFull(basePath)))
            using (var modified = PngReader.ReadFile(mod1))
            using (var result = PngReader.ReadFile(FpmPaths.ToFull(output)))
            {
                Assert.AreEqual(original.GetPixel(100, 80), result.GetPixel(100, 80), "outside the edit: back to the original");
                Assert.AreEqual(modified.GetPixel(20, 40), result.GetPixel(20, 40), "inside the edit: kept as it is");
            }

            // 古い版の出力は、記録した条件（合わせた相手と差の大きさ）で作り直せる。設定をあとで変えても影響しない。
            project.target.ignoreTinyDifferences = false;
            project.versions.Add(new VersionInfo { version = "1.1.0", modifiedPath = mod2 });
            var second = _f.Build();
            Assert.AreEqual(2, second.Diffs.Count);
            using (var package = PatchPackage.Open(second.PackagePath))
                Assert.AreEqual(ignored.OutputSha256, package.Manifest.Target.Bases[1].Sha256);
            AssertSamePixels(mod2, FpmPaths.ToFull(_f.Apply(second.PackagePath, output, ApplyModes.Overwrite)));

            // 合わせた相手の元ファイルを一覧から外すと作り直せないので、履歴だけに含める。
            var other = _f.Asset("other.png", Png((x, y, c) => 255 - Pattern(x, y, c)));
            project.bases.Clear();
            BuildFixture.AddBase(project, "other", other);
            var third = _f.Build();
            Assert.AreEqual(1, third.Diffs.Count);
            Assert.Contains(L.Tr("build.previousNotReproducible", "v1.0.0"), third.Notes);
            using (var package = PatchPackage.Open(third.PackagePath))
                Assert.AreEqual(ignored.OutputSha256, package.Manifest.History.Single().OutputSha256);
        }

        /// <summary>扱えない画像・大きさの合う元画像がない場合・設定を切った場合は、従来の方式で改変ファイルそのものを出力する。</summary>
        [Test]
        public void FallsBackToByteDiff([Values("16bit", "size", "notPng", "off")] string reason)
        {
            var basePath = _f.Asset("base.png", Png(Pattern));
            var bytes = reason == "16bit" ? TestPng.Encode(Width, Height, TestPng.Rgba, 16, (x, y, c) => Pattern(x, y, c) * 257)
                : reason == "size" ? TestPng.Encode(Width / 2, Height, TestPng.Rgba, 8, Pattern)
                : reason == "notPng" ? Enumerable.Range(0, 5000).Select(i => (byte)(i * i)).ToArray()
                : Png((x, y, c) => Edit(x, y, c, 10, 60));
            var project = _f.CreateProject(basePath, _f.Hidden("mod.png", bytes));
            project.target.imageDiff = reason != "off";
            var result = _f.Build();
            Assert.IsFalse(result.Diffs.Single().Image);
            Assert.AreEqual(Sha(CreatorPaths.Resolve(project.versions[0].modifiedPath)), result.OutputSha256);
            Assert.IsFalse(project.versions[0].builtImage.IsUsed);
            Assert.AreEqual(reason == "off" ? 0 : 1, result.Notes.Count);
            if (reason != "notPng") _f.Apply(result.PackagePath, basePath);
        }

        /// <summary>画素では大きく変わっていても、ファイルとしてはほとんど同じなら、従来の方式の方が小さい。</summary>
        [Test]
        public void SmallerMethodIsChosen()
        {
            var random = new System.Random(1);
            var noise = new byte[(Height + 8) * Width * 4];
            random.NextBytes(noise);
            byte[] Scrolled(int rows) => TestPng.Encode(Width, Height, TestPng.Rgba, 8, (x, y, c) => noise[((y + rows) * Width + x) * 4 + c],
                level: System.IO.Compression.CompressionLevel.NoCompression);
            var basePath = _f.Asset("base.png", Scrolled(8));
            _f.CreateProject(basePath, _f.Hidden("mod.png", Scrolled(0)));
            var result = _f.Build();
            Assert.IsFalse(result.Diffs.Single().Image);
            Assert.Less(result.Diffs.Single().Size, noise.Length / 4);
        }

        /// <summary>大きさの違う元画像が混ざっていれば、その分だけ従来の方式で、書き直したPNGへの差分を作る。</summary>
        [Test]
        public void BaseWithAnotherSize_GetsByteDiffToTheSameOutput()
        {
            var basePath = _f.Asset("base.png", Png(Pattern));
            var smaller = _f.Asset("smaller.png", TestPng.Encode(Width / 2, Height / 2, TestPng.Rgba, 8, Pattern));
            var mod = _f.Hidden("mod.png", Png((x, y, c) => Edit(x, y, c, 10, 60)));
            var project = _f.CreateProject(basePath, mod);
            BuildFixture.AddBase(project, "smaller", smaller);
            var result = _f.Build();
            CollectionAssert.AreEqual(new[] { true, false }, result.Diffs.Select(d => d.Image));
            AssertSamePixels(mod, FpmPaths.ToFull(_f.Apply(result.PackagePath, smaller)));
        }

        /// <summary>テクスチャのパッチは.texpatchで出す。以前の.fbxpatchが残っていれば知らせ、それも読める。</summary>
        [Test]
        public void Package_UsesTextureExtension()
        {
            var basePath = _f.Asset("base.png", Png(Pattern));
            _f.CreateProject(basePath, _f.Hidden("mod.png", Png((x, y, c) => Edit(x, y, c, 10, 60))));
            var package = _f.Build().PackagePath;
            Assert.AreEqual(".texpatch", Path.GetExtension(package));

            var old = Path.ChangeExtension(package, ".fbxpatch");
            File.Copy(package, old);
            Assert.IsTrue(_f.Build().Notes.Any(n => n.Contains(Path.GetFileName(old))), "the leftover file is reported");

            foreach (var extension in new[] { ".texpatch", ".fbxpatch" })
            {
                var path = _f.Folder + "/patch" + extension;
                Importing.PatchImportWatcher.Suppress(path);
                var asset = AssetDatabase.LoadAssetAtPath<Importing.FbxPatchAsset>(_f.Asset("patch" + extension, File.ReadAllBytes(package)));
                Assert.IsTrue(asset != null && asset.IsValid, extension);
                // Inspectorに出るファイルの種類
                StringAssert.Contains(extension == ".texpatch" ? "(Tex Patch Asset)" : "(Fbx Patch Asset)", ObjectNames.GetInspectorTitle(asset));
            }
            Assert.AreEqual(2, AssetDatabase.FindAssets("t:" + nameof(Importing.FbxPatchAsset), new[] { _f.Folder }).Length, "both kinds are listed");
            Assert.AreEqual(".fbxpatch", PatchPackage.ExtensionFor(TargetTypes.Fbx));
            Assert.IsFalse(PatchPackage.IsPatchFile("Assets/a.png"));
        }

        /// <summary>従来の方式でビルドした版があるプロジェクトを、画像専用の差分に切り替える。</summary>
        [Test]
        public void SwitchingFromByteDiff()
        {
            var basePath = _f.Asset("base.png", Png(Pattern));
            var mod = _f.Hidden("mod.png", Png((x, y, c) => Edit(x, y, c, 10, 60)));
            var project = _f.CreateProject(basePath, mod);
            project.target.imageDiff = false;
            var old = _f.Build();
            Assert.AreEqual(Sha(mod), old.OutputSha256);
            project.versions[0].builtSourceSha256 = ""; // この機能より前の記録
            var output = _f.Apply(old.PackagePath, basePath);

            // 同じ版のまま切り替えると、出力ファイルが変わるのでB02で確かめる。
            project.target.imageDiff = true;
            _f.Ui.Answer = false;
            LogAssert.Expect(LogType.Warning, new Regex("B02"));
            Assert.Throws<OperationCanceledException>(() => _f.Build());

            // 版を上げれば、改変ファイルが同じままでもビルドでき、前の版の出力（改変ファイルそのもの）から更新できる。
            _f.Ui.Answer = true;
            project.versions.Add(new VersionInfo { version = "1.0.1", modifiedPath = mod });
            var result = _f.Build();
            using (var package = PatchPackage.Open(result.PackagePath))
                Assert.AreEqual(Sha(mod), package.Manifest.Target.Bases[1].Sha256);
            Assert.Less(result.Diffs[1].Size, 60, "same pixels");
            AssertSamePixels(mod, FpmPaths.ToFull(_f.Apply(result.PackagePath, output, ApplyModes.Overwrite)));
        }

        /// <summary>取り込んだ既存の差分は改変ファイルそのものを作るので、それを使うときは従来の方式になる。</summary>
        [Test]
        public void ImportedDiff_DisablesImageDiff()
        {
            var basePath = _f.Asset("base.png", Png(Pattern));
            var mod = _f.Hidden("mod.png", Png((x, y, c) => Edit(x, y, c, 10, 60)));
            var project = _f.CreateProject(basePath, mod);
            project.target.imageDiff = false;
            var diff = Path.Combine(Path.GetDirectoryName(mod), "existing.hdiff");
            using (var package = PatchPackage.Open(_f.Build().PackagePath)) package.ExtractDiff(package.Manifest.Target.Bases[0], diff);
            ExistingDiffImporter.Import(project, project.bases[0], diff, FpmServices.Engine);

            project.target.imageDiff = true;
            var result = _f.Build();
            Assert.IsTrue(result.Diffs.Single().Imported);
            Assert.AreEqual(Sha(mod), result.OutputSha256);
            Assert.Contains(L.Tr("build.imageImported"), result.Notes);
        }

        /// <summary>画像専用の差分を含むパッチは、それを読める版のツールを求める。</summary>
        [Test]
        public void MinToolVersion_IsRaised()
        {
            var basePath = _f.Asset("base.png", Png(Pattern));
            var project = _f.CreateProject(basePath, _f.Hidden("mod.png", Png((x, y, c) => Edit(x, y, c, 10, 60))));
            project.minToolVersion = "0.1.0";
            SemVer.TryParse(ToolInfo.ImageDiffVersion, out var first);
            SemVer.TryParse(ToolInfo.Version, out var current);
            var expected = current.CompareTo(first) < 0 ? current : first;
            using (var package = PatchPackage.Open(_f.Build().PackagePath)) Assert.AreEqual(expected.ToString(), package.Manifest.MinToolVersion);

            project.target.imageDiff = false;
            LogAssert.Expect(LogType.Warning, new Regex("B02"));
            using (var package = PatchPackage.Open(_f.Build().PackagePath)) Assert.AreEqual("0.1.0", package.Manifest.MinToolVersion);
        }

        /// <summary>この設定がなかったころのパッチプロジェクトでも、画像専用の差分は既定でオンになる。</summary>
        [Test]
        public void OldProject_UsesImageDiffByDefault()
        {
            var project = _f.CreateProject(_f.Asset("base.png", Png(Pattern)), "");
            var path = AssetDatabase.GetAssetPath(project);
            AssetDatabase.SaveAssets();
            var full = FpmPaths.ToFull(path);
            var yaml = Regex.Replace(File.ReadAllText(full), @"\n    (imageDiff|ignoreTinyDifferences): \d|\n    builtSourceSha256:[^\n]*|\n    builtImage:(\n      [^\n]*)*", "");
            StringAssert.DoesNotContain("imageDiff", yaml);
            StringAssert.DoesNotContain("builtImage", yaml);
            File.WriteAllText(full, yaml);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var loaded = AssetDatabase.LoadAssetAtPath<PatchProject>(path);
            Assert.IsTrue(loaded.target.imageDiff);
            Assert.IsFalse(loaded.target.ignoreTinyDifferences);
            Assert.IsFalse(loaded.versions[0].builtImage.IsUsed);
        }
    }
}
