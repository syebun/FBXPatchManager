using UnityEditor.AssetImporters;
using UnityEngine;

namespace Syebun.FbxPatchManager.Importing
{
    /// <summary>FBXのパッチ（.fbxpatch）を読み込む。</summary>
    [ScriptedImporter(1, "fbxpatch")]
    public sealed class FbxPatchImporter : PatchImporter
    {
        protected override FbxPatchAsset CreateAsset() => ScriptableObject.CreateInstance<FbxPatchAsset>();
    }
}
