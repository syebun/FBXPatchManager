using System.Collections.Generic;
using Syebun.FbxPatchManager.Core;

namespace Syebun.FbxPatchManager.Creator.Building
{
    /// <summary>ビルドの結果。</summary>
    public sealed class BuildResult : OperationResult
    {
        public string PackagePath;
        public string Version;
        public long OutputSize;
        public string OutputSha256;
        public double Seconds;
        public List<BuiltDiff> Diffs { get; } = new List<BuiltDiff>();
        /// <summary>警告ではない補足（古い版の改変FBXが見つからないなど）。</summary>
        public List<string> Notes { get; } = new List<string>();
    }

    public sealed class BuiltDiff
    {
        public string Label;
        public string Kind;
        public long Size;
        public double Ratio;
        /// <summary>取り込んだ既存差分を使ったか。</summary>
        public bool Imported;
        /// <summary>画像専用の差分か（falseならHDiffPatch形式）。</summary>
        public bool Image;
    }

    /// <summary>ビルド中の進捗表示と確認。画面ではダイアログ、テストでは固定の答えを返す。</summary>
    public interface IBuildInteraction
    {
        /// <summary>進捗を表示する。キャンセルされたらtrue。</summary>
        bool Progress(string message, float progress);

        /// <summary>確認が要る警告（B02：同じ版で内容が違う、B03：差分が大きい）で続行するか。</summary>
        bool ConfirmWarning(FpmWarningCode code, string detail);
    }
}
