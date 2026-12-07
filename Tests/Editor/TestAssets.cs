using System.IO;
using Syebun.FbxPatchManager.Services;
using UnityEditor;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>テスト用の一時フォルダ（Assets配下）。終わったらフォルダごと消す。</summary>
    sealed class TestAssets : System.IDisposable
    {
        public string Folder { get; }

        public TestAssets()
        {
            var name = "_FPM_Test_" + Path.GetRandomFileName().Replace(".", "");
            AssetDatabase.CreateFolder("Assets", name);
            Folder = "Assets/" + name;
        }

        public string Path_(string fileName) => $"{Folder}/{fileName}";

        public string Full(string fileName) => FpmPaths.ToFull(Path_(fileName));

        public void Dispose()
        {
            if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
        }
    }
}
