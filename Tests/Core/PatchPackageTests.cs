using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using NUnit.Framework;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Core.Package;

namespace Syebun.FbxPatchManager.Tests
{
    public class PatchPackageTests
    {
        string _dir;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "fpm_tests_" + Path.GetRandomFileName());
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        PatchManifest ManifestFor(string diffPath, byte[] diff)
        {
            var m = ManifestSerializerTests.Valid();
            var d = m.Target.Bases[0].Diff;
            d.Path = "diffs/body.hdiff";
            d.Size = diff.Length;
            d.Sha256 = Sha256Hasher.ComputeBytes(diff);
            File.WriteAllBytes(diffPath, diff);
            return m;
        }

        [Test]
        public void WriteOpenExtract_RoundTrips()
        {
            var diff = Encoding.ASCII.GetBytes("HDIFFSF20&zstd\0dummy");
            var diffPath = Path.Combine(_dir, "in.hdiff");
            var m = ManifestFor(diffPath, diff);
            var pkg = Path.Combine(_dir, "t.fbxpatch");
            PatchPackageWriter.Write(pkg, m, new Dictionary<string, string> { { "diffs/body.hdiff", diffPath } });

            using (var p = PatchPackage.Open(pkg))
            {
                var outPath = Path.Combine(_dir, "out.hdiff");
                p.ExtractDiff(p.Manifest.Target.Bases[0], outPath);
                CollectionAssert.AreEqual(diff, File.ReadAllBytes(outPath));
            }
        }

        [Test]
        public void ExtractDiff_TamperedIsE03()
        {
            var diff = new byte[] { 1, 2, 3 };
            var diffPath = Path.Combine(_dir, "in.hdiff");
            var m = ManifestFor(diffPath, diff);
            var pkg = Path.Combine(_dir, "t.fbxpatch");
            PatchPackageWriter.Write(pkg, m, new Dictionary<string, string> { { "diffs/body.hdiff", diffPath } });

            // 差分を書き換える
            using (var zip = ZipFile.Open(pkg, ZipArchiveMode.Update))
            {
                zip.GetEntry("diffs/body.hdiff").Delete();
                using (var s = zip.CreateEntry("diffs/body.hdiff").Open()) s.Write(new byte[] { 9, 9, 9 }, 0, 3);
            }

            using (var p = PatchPackage.Open(pkg))
            {
                var e = Assert.Throws<FpmException>(() => p.ExtractDiff(p.Manifest.Target.Bases[0], Path.Combine(_dir, "o")));
                Assert.AreEqual(FpmErrorCode.E03DiffCorrupted, e.Code);
            }
        }

        [Test]
        public void Write_RejectsZipSlipEntry()
        {
            var diffPath = Path.Combine(_dir, "in.hdiff");
            var m = ManifestFor(diffPath, new byte[] { 1 });
            var e = Assert.Throws<FpmException>(() => PatchPackageWriter.Write(Path.Combine(_dir, "t.fbxpatch"), m,
                new Dictionary<string, string> { { "diffs/body.hdiff", diffPath }, { "../evil.txt", diffPath } }));
            Assert.AreEqual(FpmErrorCode.E07ManifestInvalid, e.Code);
        }

        [Test]
        public void Open_ManifestWithTraversalPathIsRejected()
        {
            var pkg = Path.Combine(_dir, "evil.fbxpatch");
            var m = ManifestSerializerTests.Valid();
            var json = ManifestSerializer.Serialize(m).Replace("diffs/body.hdiff", "../../evil.hdiff");
            using (var zip = ZipFile.Open(pkg, ZipArchiveMode.Create))
            using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open()))
                w.Write(json);
            var e = Assert.Throws<FpmException>(() => PatchPackage.Open(pkg).Dispose());
            Assert.AreEqual(FpmErrorCode.E07ManifestInvalid, e.Code);
        }

        [Test]
        public void Open_NotZipIsE07()
        {
            var pkg = Path.Combine(_dir, "bad.fbxpatch");
            File.WriteAllText(pkg, "not a zip");
            var e = Assert.Throws<FpmException>(() => PatchPackage.Open(pkg).Dispose());
            Assert.AreEqual(FpmErrorCode.E07ManifestInvalid, e.Code);
        }
    }
}
