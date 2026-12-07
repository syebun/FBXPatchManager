namespace Syebun.FbxPatchManager.Prefabs
{
    /// <summary>元Prefabの種類（内部設計書8.1）。</summary>
    public enum PrefabKind
    {
        /// <summary>元ファイルを参照していない（対象外）。</summary>
        None,
        /// <summary>元FBXのVariant（多段を含む）。</summary>
        Variant,
        /// <summary>元FBXのインスタンスを内部にネストした通常のPrefab。</summary>
        Nested,
        /// <summary>リンクのない（Unpack済みの）Prefab。サブアセットだけを参照している。</summary>
        Unpacked,
    }

    /// <summary>オブジェクトの対応付けの方法（外部仕様書9.3）。</summary>
    public enum ObjectMatching
    {
        ByHierarchy,
        ByName,
    }
}
