using System.Collections.Generic;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Manifest;

namespace Syebun.FbxPatchManager.Targets
{
    /// <summary>
    /// ターゲット種別（fbx / texture など）ごとの扱い。
    /// 新しい種別は、このインターフェースを実装したクラス（引数なしのコンストラクタ付き）を追加するだけで登録される。
    /// </summary>
    public interface ITargetHandler
    {
        /// <summary>マニフェストのtarget.typeの値。</summary>
        string Type { get; }

        /// <summary>検出の候補にする拡張子（小文字、ドット付き）。</summary>
        IReadOnlyCollection<string> GetCandidateExtensions(PatchTarget target);

        /// <summary>Prefab生成（M4）の対象か。</summary>
        bool SupportsPrefabGeneration { get; }

        /// <summary>出力をインポートした後の処理（importOverridesの適用など）。</summary>
        void AfterImport(string assetPath, PatchTarget target, OperationResult result);
    }
}
