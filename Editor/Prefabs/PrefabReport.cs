using System.Collections.Generic;
using System.Text;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Localization;

namespace Syebun.FbxPatchManager.Prefabs
{
    /// <summary>生成レポート（外部仕様書9.5）。警告はWarningsに、それ以外の明細は各リストに入れる。</summary>
    public sealed class PrefabReport : OperationResult
    {
        public string SourcePrefabPath;
        public string GeneratedPrefabPath;
        public PrefabKind Kind;
        /// <summary>生成ではなく、元のPrefabをそのまま書き換えた（上書き適用のマテリアル差し替え）。</summary>
        public bool UpdatedInPlace;
        /// <summary>失敗したときのエラー（成功ならnull）。</summary>
        public string Error;

        public int KeptPropertyOverrides;
        public int KeptAddedComponents;
        public int KeptAddedObjects;

        /// <summary>多段を保って生成したときの、途中の段の生成物。</summary>
        public List<string> AdditionalGeneratedPaths { get; } = new List<string>();
        /// <summary>失われたオーバーライド（W05）。</summary>
        public List<string> LostOverrides { get; } = new List<string>();
        /// <summary>親の対応先がなくルート直下へ移った追加オブジェクト。</summary>
        public List<string> MovedObjects { get; } = new List<string>();
        /// <summary>付け替えた参照。</summary>
        public List<string> RemappedReferences { get; } = new List<string>();
        /// <summary>残った元ファイルへの参照（W06）。</summary>
        public List<string> RemainingReferences { get; } = new List<string>();
        /// <summary>警告ではない確認事項（マテリアル枠の増加など）。</summary>
        public List<string> Notes { get; } = new List<string>();

        public bool Succeeded => Error == null && GeneratedPrefabPath != null;

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine(UpdatedInPlace ? L.Tr("report.updatedInPlace", SourcePrefabPath) : L.Tr("report.source", SourcePrefabPath, L.Tr("prefabKind." + Kind)));
            if (Error != null)
            {
                sb.AppendLine(L.Tr("report.failed", Error));
                return sb.ToString();
            }
            if (UpdatedInPlace)
            {
                Section(sb, "report.notes", Notes);
                foreach (var w in Warnings) sb.AppendLine($"  {w.ShortCode}: {L.Tr("warning." + w.ShortCode)} {w.Detail}");
                return sb.ToString();
            }
            sb.AppendLine(L.Tr("report.generated", GeneratedPrefabPath));
            foreach (var p in AdditionalGeneratedPaths) sb.AppendLine("  + " + p);
            sb.AppendLine(L.Tr("report.kept", KeptPropertyOverrides, KeptAddedComponents, KeptAddedObjects));
            Section(sb, "report.lost", LostOverrides);
            Section(sb, "report.moved", MovedObjects);
            Section(sb, "report.remapped", RemappedReferences);
            Section(sb, "report.remaining", RemainingReferences);
            Section(sb, "report.notes", Notes);
            foreach (var w in Warnings) sb.AppendLine($"  {w.ShortCode}: {L.Tr("warning." + w.ShortCode)} {w.Detail}");
            return sb.ToString();
        }

        static void Section(StringBuilder sb, string key, List<string> items)
        {
            if (items.Count == 0) return;
            sb.AppendLine(L.Tr(key, items.Count));
            const int max = 50;
            for (var i = 0; i < items.Count && i < max; i++) sb.AppendLine("  - " + items[i]);
            if (items.Count > max) sb.AppendLine($"  ... (+{items.Count - max})");
        }
    }
}
