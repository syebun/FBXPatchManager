using System;

namespace Syebun.FbxPatchManager.Core.Manifest
{
    /// <summary>
    /// パッチの版（バージョンラベル）。版は自由な文字列（「1.2.0」「2024冬」「β2」など）で、
    /// 新旧はマニフェストのversionOrder（配布者のプロジェクトでの並び順。大きいほど新しい）で決める。
    /// versionOrderのない古いパッチは、SemVerとして比べる。
    /// </summary>
    public static class PatchVersions
    {
        /// <summary>バージョンラベルの最大の長さ。</summary>
        public const int MaxLabelLength = 64;

        /// <summary>バージョンラベルとして使えるか（空でなく、改行を含まず、長すぎない）。</summary>
        public static bool IsValidLabel(string label) =>
            !string.IsNullOrWhiteSpace(label) && label.Trim().Length <= MaxLabelLength && label.IndexOfAny(new[] { '\r', '\n', '\t' }) < 0;

        /// <summary>表示用。SemVerなら先頭に「v」を付け、それ以外はそのまま出す。</summary>
        public static string Display(string label)
        {
            if (string.IsNullOrWhiteSpace(label)) return "-";
            var trimmed = label.Trim();
            return SemVer.TryParse(trimmed, out _) ? "v" + trimmed : trimmed;
        }

        /// <summary>新旧を比べる（aが古ければ負）。</summary>
        public static int Compare(PatchManifest a, PatchManifest b) =>
            Compare(a?.Version, a?.VersionOrder, b?.Version, b?.VersionOrder);

        /// <summary>
        /// 新旧を比べる。両方に並び順があればそれで、なければ両方がSemVerならSemVerで比べる。
        /// どちらでも比べられなければ、並び順やSemVerを持つ方を新しいとし、最後は文字列で比べる（順序を決めるため）。
        /// </summary>
        public static int Compare(string labelA, int? orderA, string labelB, int? orderB)
        {
            if (orderA.HasValue && orderB.HasValue && orderA.Value != orderB.Value) return orderA.Value.CompareTo(orderB.Value);
            var semA = SemVer.TryParse(labelA, out var va);
            var semB = SemVer.TryParse(labelB, out var vb);
            if (semA && semB) return va.CompareTo(vb);
            if (orderA.HasValue != orderB.HasValue) return orderA.HasValue ? 1 : -1;
            if (semA != semB) return semA ? 1 : -1;
            return string.CompareOrdinal(labelA ?? "", labelB ?? "");
        }
    }
}
