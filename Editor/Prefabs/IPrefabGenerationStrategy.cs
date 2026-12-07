using UnityEngine;

namespace Syebun.FbxPatchManager.Prefabs
{
    /// <summary>
    /// 元Prefabの種類ごとの生成方式（内部設計書8.2〜8.4）。[FpmOrder]の小さい順に判定し、最初に引き受けたものが生成する。
    /// </summary>
    public interface IPrefabGenerationStrategy
    {
        PrefabKind Kind { get; }

        /// <summary>この方式で扱える元Prefabか。</summary>
        bool CanHandle(GameObject sourcePrefab, string originalAssetPath);

        /// <summary>生成してcontext.DestinationPathへ保存する。共通の手順（補正・検査・参照の付け替え）はpipelineに任せる。</summary>
        void Generate(PrefabGenerationContext context, PrefabPipeline pipeline, PrefabReport report);
    }

    /// <summary>生成後・差し替え前後の補正（内部設計書8.6）。VRChat向けの補正などが実装する。</summary>
    public interface IPrefabFixup
    {
        /// <summary>差し替え前に必要な情報を控える。</summary>
        void Capture(PrefabGenerationContext context, GameObject root);

        /// <summary>差し替えと参照の付け替えの後に補正する。</summary>
        void Apply(PrefabGenerationContext context, GameObject root, PrefabReport report);
    }

    /// <summary>生成結果の検査（内部設計書8.7）。保存の直前に呼ぶ。</summary>
    public interface IReportCheck
    {
        void Check(PrefabGenerationContext context, GameObject root, PrefabReport report);
    }
}
