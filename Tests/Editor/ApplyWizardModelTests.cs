using NUnit.Framework;
using Syebun.FbxPatchManager.UI;

namespace Syebun.FbxPatchManager.Tests
{
    public class ApplyWizardModelTests
    {
        // 既定の出力先はパッチパッケージのあるフォルダ。Assets配下にないときは Assets。
        [TestCase("Assets/Patches/a.fbxpatch", "9b addFacials", "Assets/Patches")]
        [TestCase("Assets/a.fbxpatch", "Mod", "Assets")]
        [TestCase("Assets/Patches/Sub/a.fbxpatch", "a/b:c", "Assets/Patches/Sub")]
        [TestCase("Packages/x/a.fbxpatch", "Mod", "Assets")]
        public void DefaultOutputFolder_IsPatchFolder(string patch, string name, string expected)
        {
            Assert.AreEqual(expected, ApplyWizardModel.DefaultOutputFolder(patch, name));
        }
    }
}
