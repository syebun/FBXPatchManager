using System.IO;
using System.Text.RegularExpressions;
using Syebun.FbxPatchManager.Services;
using UnityEditor;

namespace Syebun.FbxPatchManager.Applying
{
    /// <summary>
    /// インポート設定の引き継ぎ（内部設計書7.3）。
    /// 元ファイルの.metaをテキストのまま複製し、guidの行だけを新しい値に書き換えて、出力ファイルより先に置く。
    /// Humanoidのボーン対応や外部マテリアルの割り当てもそのまま引き継がれる（M0で確認済み）。
    /// </summary>
    public static class ImporterSettingsCloner
    {
        static readonly Regex GuidLine = new Regex(@"^guid: [0-9a-f]{32}(?=[ \t]*\r?$)", RegexOptions.Multiline);
        static readonly Regex BundleName = new Regex(@"^(\s*assetBundleName:).*$", RegexOptions.Multiline);
        static readonly Regex BundleVariant = new Regex(@"^(\s*assetBundleVariant:).*$", RegexOptions.Multiline);

        /// <summary>
        /// destinationAssetPath用の.metaを書く。元の.metaがなければnullを返す（呼び出し側でCopyImporterSettingsを使う）。
        /// </summary>
        /// <returns>新しいGUID</returns>
        public static string WriteClonedMeta(string sourceAssetPath, string destinationAssetPath)
        {
            var sourceMeta = FpmPaths.ToFull(sourceAssetPath) + ".meta";
            if (!File.Exists(sourceMeta)) return null;

            var text = File.ReadAllText(sourceMeta);
            if (!GuidLine.IsMatch(text)) return null;

            var guid = GUID.Generate().ToString();
            text = GuidLine.Replace(text, "guid: " + guid, 1);
            // 元ファイルと同じAssetBundleに入らないようにする。
            text = BundleName.Replace(text, "$1");
            text = BundleVariant.Replace(text, "$1");
            File.WriteAllText(FpmPaths.ToFull(destinationAssetPath) + ".meta", text);
            return guid;
        }

        /// <summary>代替手段：インポート後にインポーター同士で設定を複製する。</summary>
        public static void CopyImporterSettings(string sourceAssetPath, string destinationAssetPath)
        {
            var source = AssetImporter.GetAtPath(sourceAssetPath);
            var destination = AssetImporter.GetAtPath(destinationAssetPath);
            if (source == null || destination == null || source.GetType() != destination.GetType()) return;
            EditorUtility.CopySerialized(source, destination);
            destination.assetBundleName = null;
            destination.SaveAndReimport();
        }
    }
}
