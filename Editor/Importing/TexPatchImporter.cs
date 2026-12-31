using UnityEditor.AssetImporters;
using UnityEngine;

namespace Syebun.FbxPatchManager.Importing
{
    /// <summary>テクスチャのパッチ（.texpatch）を読み込む。</summary>
    [ScriptedImporter(1, "texpatch")]
    public sealed class TexPatchImporter : PatchImporter
    {
        protected override FbxPatchAsset CreateAsset() => ScriptableObject.CreateInstance<TexPatchAsset>();
    }
}
