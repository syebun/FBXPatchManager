using System.Linq;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Core.Detection;
using Syebun.FbxPatchManager.Core.Records;

namespace Syebun.FbxPatchManager.Core.State
{
    /// <summary>外部仕様書6.3の状態。</summary>
    public enum TargetState
    {
        NoBase,
        Applicable,
        Applied,
        UpdateAvailable,
        UnknownContent,
    }

    public sealed class TargetStatus
    {
        public TargetState State { get; }
        /// <summary>適用に使えるファイル（ベースと一致、または更新用の差分がある旧版の出力）。</summary>
        public FileMatch Applicable { get; }
        /// <summary>この版の出力と一致するファイル。</summary>
        public FileMatch Applied { get; }
        /// <summary>旧版の出力と一致するファイル。</summary>
        public FileMatch Outdated { get; }
        /// <summary>適用記録の出力先にあるが、どの既知ハッシュとも一致しないファイル。</summary>
        public string UnknownContentPath { get; }

        public TargetStatus(TargetState state, FileMatch applicable, FileMatch applied, FileMatch outdated, string unknownContentPath)
        {
            State = state;
            Applicable = applicable;
            Applied = applied;
            Outdated = outdated;
            UnknownContentPath = unknownContentPath;
        }
    }

    /// <summary>検出結果と適用記録から状態を判定する。判定の中心はハッシュで、記録は内容不明の検出にだけ使う。</summary>
    public static class PatchStateEvaluator
    {
        public static TargetStatus Evaluate(TargetDetection detection, ApplyRecord record, IFileCatalog catalog)
        {
            var applied = detection.Matches.FirstOrDefault(m => m.Kind == MatchKind.CurrentOutput);
            var outdated = detection.Matches.FirstOrDefault(m => m.Kind == MatchKind.HistoryOutput);
            var applicable =
                detection.Matches.FirstOrDefault(m => m.Kind == MatchKind.HistoryOutput && m.Base != null) ??
                detection.Matches.FirstOrDefault(m => m.Kind == MatchKind.Base && m.MatchedByHint) ??
                detection.Matches.FirstOrDefault(m => m.Kind == MatchKind.Base);

            string unknown = null;
            if (record != null && !string.IsNullOrEmpty(record.OutputPath))
            {
                var file = catalog.Find(record.OutputPath);
                if (file != null && detection.Matches.All(m => m.File.AssetPath != file.AssetPath)) unknown = file.AssetPath;
            }

            TargetState state;
            if (applied != null) state = TargetState.Applied;
            else if (outdated != null) state = TargetState.UpdateAvailable;
            else if (unknown != null) state = TargetState.UnknownContent;
            else if (applicable != null) state = TargetState.Applicable;
            else state = TargetState.NoBase;

            return new TargetStatus(state, applicable, applied, outdated, unknown);
        }
    }
}
