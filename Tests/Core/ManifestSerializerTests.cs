using NUnit.Framework;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Manifest;

namespace Syebun.FbxPatchManager.Tests
{
    public class ManifestSerializerTests
    {
        static readonly string Hash = new string('a', 64);

        internal static PatchManifest Valid() => new PatchManifest
        {
            Id = "jp.example.test",
            DisplayName = "Test",
            Version = "1.0.0",
            Targets =
            {
                new PatchTarget
                {
                    Key = "body",
                    Type = TargetTypes.Fbx,
                    Output = new OutputInfo { FileName = "body_v1.fbx", Size = 1, Sha256 = Hash },
                    Bases =
                    {
                        new PatchBase
                        {
                            Label = "original",
                            Size = 1,
                            Sha256 = Hash,
                            Diff = new DiffEntry { Path = "diffs/body.hdiff", Size = 1, Sha256 = Hash },
                        }
                    }
                }
            }
        };

        [Test]
        public void RoundTrip_KeepsFieldsAndUnknownKeys()
        {
            var json = ManifestSerializer.Serialize(Valid()).TrimEnd().TrimEnd('}') + ",\"futureField\":42}";
            var m = ManifestSerializer.Deserialize(json);
            Assert.AreEqual("jp.example.test", m.Id);
            Assert.AreEqual("diffs/body.hdiff", m.Target.Bases[0].Diff.Path);
            StringAssert.Contains("futureField", ManifestSerializer.Serialize(m));
        }

        [Test]
        public void Validate_RejectsTwoTargets()
        {
            var m = Valid();
            m.Targets.Add(Valid().Target);
            var e = Assert.Throws<FpmException>(() => ManifestSerializer.Validate(m));
            Assert.AreEqual(FpmErrorCode.E07ManifestInvalid, e.Code);
        }

        [Test]
        public void Validate_RejectsPrefabOnTexture()
        {
            var m = Valid();
            m.Target.Type = TargetTypes.Texture;
            m.Target.Prefab = new PrefabRule();
            Assert.Throws<FpmException>(() => ManifestSerializer.Validate(m));
        }

        [Test]
        public void Validate_RejectsBadHash()
        {
            var m = Valid();
            m.Target.Output.Sha256 = "XYZ";
            Assert.Throws<FpmException>(() => ManifestSerializer.Validate(m));
        }

        [Test]
        public void Validate_NewerToolRequiredIsE05()
        {
            var m = Valid();
            m.MinToolVersion = "99.0.0";
            var e = Assert.Throws<FpmException>(() => ManifestSerializer.Validate(m));
            Assert.AreEqual(FpmErrorCode.E05ToolTooOld, e.Code);
        }

        [TestCase("diffs/a.hdiff", true)]
        [TestCase("a.hdiff", true)]
        [TestCase("../a.hdiff", false)]
        [TestCase("diffs/../../a", false)]
        [TestCase("/abs/a", false)]
        [TestCase("C:/a", false)]
        [TestCase("diffs\\a", false)]
        [TestCase("diffs//a", false)]
        public void IsSafeEntryPath(string path, bool expected)
        {
            Assert.AreEqual(expected, ManifestSerializer.IsSafeEntryPath(path));
        }

        [TestCase("1.2.3", "1.2.10", -1)]
        [TestCase("2.0.0", "1.9.9", 1)]
        [TestCase("1.0.0", "1.0.0", 0)]
        public void SemVer_Compare(string a, string b, int sign)
        {
            Assert.IsTrue(SemVer.TryParse(a, out var va));
            Assert.IsTrue(SemVer.TryParse(b, out var vb));
            Assert.AreEqual(sign, System.Math.Sign(va.CompareTo(vb)));
        }

        [TestCase("https://example.com/readme", true)]
        [TestCase("http://example.com/a?b=c#d", true)]
        [TestCase("  https://example.com/  ", true)]
        [TestCase("file:///C:/Windows/System32/calc.exe", false)]
        [TestCase("javascript:alert(1)", false)]
        [TestCase("steam://run/1", false)]
        [TestCase("example.com/readme", false)]
        [TestCase("https://exa mple.com/", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void WebLink_AcceptsOnlyHttpUrls(string url, bool safe)
        {
            Assert.AreEqual(safe, WebLink.IsSafe(url));
        }

        [Test]
        public void ReadmeUrl_RoundTrips()
        {
            var m = Valid();
            m.ReadmeUrl = "https://example.com/readme";
            var json = ManifestSerializer.Serialize(m);
            StringAssert.Contains("\"readmeUrl\"", json);
            Assert.AreEqual("https://example.com/readme", ManifestSerializer.Deserialize(json).ReadmeUrl);
        }

        [Test]
        public void ReadmeUrl_UnsafeValueDoesNotRejectManifest()
        {
            // 開けない形式のURLはパッチを拒否せず、開かないだけにする。
            var m = Valid();
            m.ReadmeUrl = "file:///etc/passwd";
            var back = ManifestSerializer.Deserialize(ManifestSerializer.Serialize(m));
            Assert.IsNull(WebLink.Normalize(back.ReadmeUrl));
        }
    
        [Test]
        public void MaterialMap_RoundTripsAndValidates()
        {
            var m = Valid();
            m.Target.Prefab = new PrefabRule();
            m.Target.Prefab.MaterialMap.Add(new MaterialAssignment { RendererPath = "Body", Slot = 2, Material = new MaterialReference { Guid = "abc", Path = "Assets/A.mat", Name = "A" } });
            m.Target.Prefab.MaterialMap.Add(new MaterialAssignment { SourceMaterial = "Hair", Material = new MaterialReference { Path = "Assets/B.mat" } });
            var back = ManifestSerializer.Deserialize(ManifestSerializer.Serialize(m));
            Assert.AreEqual(2, back.Target.Prefab.MaterialMap.Count);
            Assert.AreEqual(2, back.Target.Prefab.MaterialMap[0].Slot);
            Assert.IsNull(back.Target.Prefab.MaterialMap[1].Slot);
            Assert.AreEqual("Hair", back.Target.Prefab.MaterialMap[1].SourceMaterial);
        }

        [TestCase(null, 0, "Hair", "Assets/A.mat")]       // slotにはrendererPathが要る
        [TestCase(null, null, null, "Assets/A.mat")]      // 対象がない
        [TestCase("Body", -1, null, "Assets/A.mat")]      // slotは0以上
        [TestCase("Body", null, null, null)]              // マテリアルがない
        [TestCase("Body", null, null, "C:/A.mat")]        // プロジェクト外のパス
        public void MaterialMap_InvalidIsRejected(string renderer, int? slot, string source, string path)
        {
            var m = Valid();
            m.Target.Prefab = new PrefabRule();
            m.Target.Prefab.MaterialMap.Add(new MaterialAssignment { RendererPath = renderer, Slot = slot, SourceMaterial = source, Material = path == null ? null : new MaterialReference { Path = path } });
            var e = Assert.Throws<FpmException>(() => ManifestSerializer.Validate(m));
            Assert.AreEqual(FpmErrorCode.E07ManifestInvalid, e.Code);
        }
    
        [TestCase("1.0.0")]
        [TestCase("2024冬")]
        [TestCase("v2-beta")]
        public void VersionLabel_IsAccepted(string label)
        {
            var m = Valid();
            m.Version = label;
            m.VersionOrder = 3;
            var back = ManifestSerializer.Deserialize(ManifestSerializer.Serialize(m));
            Assert.AreEqual(label, back.Version);
            Assert.AreEqual(3, back.VersionOrder);
        }

        [TestCase("", null)]
        [TestCase("a\nb", null)]
        [TestCase("1.0.0", 0)]
        public void VersionLabel_InvalidIsRejected(string label, int? order)
        {
            var m = Valid();
            m.Version = label;
            m.VersionOrder = order;
            var e = Assert.Throws<FpmException>(() => ManifestSerializer.Validate(m));
            Assert.AreEqual(FpmErrorCode.E07ManifestInvalid, e.Code);
        }

        [TestCase("2024冬", 2, "2024夏", 1, 1)]      // 並び順で決まる（文字の順ではない）
        [TestCase("1.10.0", 1, "1.2.0", 2, -1)]     // 並び順が優先
        [TestCase("1.10.0", null, "1.2.0", null, 1)] // 並び順のない古いパッチはSemVer
        [TestCase("β", 1, "1.0.0", null, 1)]         // 並び順のある方が新しい
        [TestCase("1.0.0", 5, "1.0.0", 5, 0)]
        public void PatchVersions_Compare(string a, int? oa, string b, int? ob, int sign)
        {
            Assert.AreEqual(sign, System.Math.Sign(PatchVersions.Compare(a, oa, b, ob)));
            Assert.AreEqual(-sign, System.Math.Sign(PatchVersions.Compare(b, ob, a, oa)));
        }

        [TestCase("1.2.0", "v1.2.0")]
        [TestCase("2024冬", "2024冬")]
        [TestCase(" v3 ", "v3")]
        [TestCase("", "-")]
        public void PatchVersions_Display(string label, string expected)
        {
            Assert.AreEqual(expected, PatchVersions.Display(label));
        }
    }
}
