using System.IO;
using NUnit.Framework;
using Syebun.FbxPatchManager.Prefabs;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>見つからないスクリプトを含む元Prefabは、保存に失敗する前に見つけて知らせる。</summary>
    public class MissingScriptTests
    {
        TestAssets _assets;

        [SetUp]
        public void SetUp() => _assets = new TestAssets();

        [TearDown]
        public void TearDown() => _assets.Dispose();

        // 存在しないスクリプトを参照するMonoBehaviourを持つPrefab（テキスト形式）。
        const string Yaml = @"%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!1 &100
GameObject:
  m_ObjectHideFlags: 0
  serializedVersion: 6
  m_Component:
  - component: {fileID: 200}
  - component: {fileID: 300}
  m_Layer: 0
  m_Name: Broken
  m_TagString: Untagged
  m_IsActive: 1
--- !u!4 &200
Transform:
  m_ObjectHideFlags: 0
  m_GameObject: {fileID: 100}
  m_LocalRotation: {x: 0, y: 0, z: 0, w: 1}
  m_LocalPosition: {x: 0, y: 0, z: 0}
  m_LocalScale: {x: 1, y: 1, z: 1}
  m_Children: []
  m_Father: {fileID: 0}
--- !u!114 &300
MonoBehaviour:
  m_ObjectHideFlags: 0
  m_GameObject: {fileID: 100}
  m_Enabled: 1
  m_Script: {fileID: 11500000, guid: 0123456789abcdef0123456789abcdef, type: 3}
  m_Name:
";

        [Test]
        public void FindsObjectsWithMissingScripts()
        {
            var path = _assets.Path_("Broken.prefab");
            File.WriteAllText(_assets.Full("Broken.prefab"), Yaml);
            LogAssert.ignoreFailingMessages = true;
            AssetDatabase.ImportAsset(path);
            CollectionAssert.AreEqual(new[] { "Broken" }, PrefabGenerationService.ObjectsWithMissingScripts(path));

            var clean = _assets.Path_("Clean.prefab");
            var go = new GameObject("Clean");
            PrefabUtility.SaveAsPrefabAsset(go, clean);
            Object.DestroyImmediate(go);
            CollectionAssert.IsEmpty(PrefabGenerationService.ObjectsWithMissingScripts(clean));
        }
    }
}
