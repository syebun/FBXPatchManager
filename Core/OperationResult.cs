using System.Collections.Generic;

namespace Syebun.FbxPatchManager.Core
{
    /// <summary>外部仕様書11章の警告コード。</summary>
    public enum FpmWarningCode
    {
        W01AlreadyApplied,
        W02UnknownContent,
        W03OutputNameConflict,
        W04NoBackup,
        W05LostOverride,
        W06OriginalReferenceRemains,
        W07BlendShapeOrderChanged,
        /// <summary>配布者が指定したマテリアルがプロジェクトに見つからない（そのスロットは変えない）。</summary>
        W08MaterialNotFound,
        /// <summary>（配布者）同じ版番号で、以前のビルドと内容の異なる改変ファイルをビルドする。</summary>
        B02VersionContentChanged,
        /// <summary>（配布者）差分サイズが改変ファイルの閾値（既定50%）を超える。</summary>
        B03DiffTooLarge,
    }

    public sealed class FpmWarning
    {
        public FpmWarningCode Code { get; }
        public string Detail { get; }

        public FpmWarning(FpmWarningCode code, string detail)
        {
            Code = code;
            Detail = detail;
        }

        public string ShortCode => Code.ToString().Substring(0, 3);
    }

    /// <summary>処理結果。警告は例外にせずここに積む。</summary>
    public class OperationResult
    {
        public List<FpmWarning> Warnings { get; } = new List<FpmWarning>();

        public void Warn(FpmWarningCode code, string detail) => Warnings.Add(new FpmWarning(code, detail));
    }
}
