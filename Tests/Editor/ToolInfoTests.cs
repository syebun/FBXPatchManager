using System.IO;
using NUnit.Framework;
using Syebun.FbxPatchManager.Core;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>ToolInfo.Versionが package.json の"version"と一致すること。</summary>
    public class ToolInfoTests
    {
        [Test]
        public void Version_MatchesPackageJson()
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ToolInfo).Assembly);
            Assert.IsNotNull(info, "package info");
            Assert.AreEqual(info.version, ToolInfo.Version);
            Assert.IsTrue(ToolInfo.IsVersionKnown);

            var fromFile = ToolInfo.PackageJson.Read(Path.Combine(info.resolvedPath, "package.json"));
            Assert.AreEqual(info.version, fromFile);
        }

        [Test]
        public void PackageJson_FindsFromProjectRoot()
        {
            // 埋め込み・PackageCacheのどちらに入っていても、プロジェクトのルートから見つかる（file:参照でプロジェクト外にある場合を除く）。
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ToolInfo).Assembly);
            var found = ToolInfo.PackageJson.FindVersion(System.Environment.CurrentDirectory);
            if (info.source == UnityEditor.PackageManager.PackageSource.Local || info.source == UnityEditor.PackageManager.PackageSource.LocalTarball)
                Assert.Ignore("package is outside the project");
            Assert.AreEqual(info.version, found);
        }

        [Test]
        public void PackageJson_IgnoresOtherPackages()
        {
            var dir = Path.Combine(Path.GetTempPath(), "fpm_tool_" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var file = Path.Combine(dir, "package.json");
                File.WriteAllText(file, "{\"name\":\"com.example.other\",\"version\":\"9.9.9\"}");
                Assert.IsNull(ToolInfo.PackageJson.Read(file));
                File.WriteAllText(file, "{\"name\":\"" + ToolInfo.PackageName + "\",\"version\":\"1.2.3\"}");
                Assert.AreEqual("1.2.3", ToolInfo.PackageJson.Read(file));
                File.WriteAllText(file, "not json");
                Assert.IsNull(ToolInfo.PackageJson.Read(file));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
