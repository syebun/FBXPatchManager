using NUnit.Framework;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Creator;
using UnityEngine;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>パッチプロジェクトの元ファイル・改変ファイルは、出力の設定の種別に合うものだけを受け付ける。</summary>
    public class TargetFilesTests
    {
        [TestCase("Assets/a/body.fbx", TargetTypes.Fbx, true)]
        [TestCase("Assets/a/BODY.FBX", TargetTypes.Fbx, true)]
        [TestCase("D:/work/body.fbx", TargetTypes.Fbx, true)]
        [TestCase("Assets/a/Face.png", TargetTypes.Fbx, false)]
        [TestCase("Assets/a/body.prefab", TargetTypes.Fbx, false)]
        [TestCase("Assets/a/Face.png", TargetTypes.Texture, true)]
        [TestCase("Assets/a/Face.PSD", TargetTypes.Texture, true)]
        [TestCase("Assets/a/body.fbx", TargetTypes.Texture, false)]
        [TestCase("", TargetTypes.Fbx, false)]
        public void Matches(string path, string type, bool expected) => Assert.AreEqual(expected, TargetFiles.Matches(path, type));

        [Test]
        public void ObjectTypeAndFilters()
        {
            Assert.AreEqual(typeof(GameObject), TargetFiles.ObjectType(TargetTypes.Fbx));
            Assert.AreEqual(typeof(Texture), TargetFiles.ObjectType(TargetTypes.Texture));
            CollectionAssert.AreEqual(new[] { "FBX", "fbx" }, TargetFiles.PanelFilters(TargetTypes.Fbx));
            StringAssert.Contains("png", TargetFiles.PanelFilters(TargetTypes.Texture)[1]);
        }
    }
}
