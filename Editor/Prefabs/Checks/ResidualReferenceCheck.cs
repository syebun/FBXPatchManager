using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Abstractions;
using UnityEngine;

namespace Syebun.FbxPatchManager.Prefabs.Checks
{
    /// <summary>元ファイルへの参照が残っていないかを調べる（W06）。</summary>
    [FpmOrder(0)]
    public sealed class ResidualReferenceCheck : IReportCheck
    {
        public void Check(PrefabGenerationContext context, GameObject root, PrefabReport report)
        {
            var remaining = ReferenceRemapper.FindReferences(root, context.Request.OriginalAssetPath);
            if (remaining.Count == 0) return;
            report.RemainingReferences.AddRange(remaining);
            report.Warn(FpmWarningCode.W06OriginalReferenceRemains, remaining.Count.ToString());
        }
    }
}
