using System;
using System.Collections.Generic;
using System.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Manifest;
using UnityEngine;
using UnityEngine.Serialization;

namespace Syebun.FbxPatchManager.Creator
{
    /// <summary>
    /// 配布者の台帳（外部仕様書7章・内部設計書5.4）。配布者のプロジェクトに置き、配布はしない。
    /// 版の管理は「元FBX（ベース）」と「各版の改変FBX」を並べて指定する方式とする。ビルドでは、選んだ版の改変FBXを出力とし、
    /// 元FBXの各版と、それより古い版の改変FBXをベースにする。
    /// ファイルのパスは、プロジェクト内ならプロジェクトからの相対パス、外なら絶対パスで持つ。
    /// </summary>
    public sealed class PatchProject : ScriptableObject, ISerializationCallbackReceiver
    {
        public const string DefaultOptions = "-m-6 -SD -c-zstd-21-24";

        /// <summary>
        /// パッチのID（マニフェストのid）。表示名をそのまま使う。利用者側は同じIDのパッチを同じものとして、
        /// 適用記録や更新の判定に使うため、配布後に表示名を変えると別のパッチとして扱われる。
        /// </summary>
        public string Id => (displayName ?? "").Trim();
        /// <summary>表示名。パッチのIDを兼ねる（Id）。</summary>
        public string displayName = "";
        /// <summary>旧形式のID（0.4.0まで）。旧形式の保管ファイルを探すためだけに読む。</summary>
        [SerializeField, HideInInspector, UnityEngine.Serialization.FormerlySerializedAs("id")] string legacyId = "";
        public string author = "";
        public string url = "";
        [TextArea(2, 6)] public string description = "";
        public string minToolVersion = ToolInfo.Version;
        public string defaultMode = ApplyModes.Separate;
        public string defaultOutputFolder = "";
        public TextAsset readme;
        /// <summary>WebのREADMEのURL（http/https）。同梱のREADMEと併用できる。利用者はパッチ管理画面から開く。</summary>
        public string readmeUrl = "";
        public List<ProductInfo> requiredProducts = new List<ProductInfo>();
        public TargetInfo target = new TargetInfo();
        public List<BaseInfo> bases = new List<BaseInfo>();
        /// <summary>
        /// 版の一覧。古い順（先頭が最も古く、末尾が最新）で、新旧はこの並びで決まる。
        /// 0.7.1までは"versions"という名前で、SemVerで並べ替えて新旧を決めていた（legacyVersions、読み込み時に移す）。
        /// </summary>
        [SerializeField] List<VersionInfo> versionList = new List<VersionInfo>();
        public List<VersionInfo> versions => versionList;
        [SerializeField, HideInInspector, FormerlySerializedAs("versions")] List<VersionInfo> legacyVersions = new List<VersionInfo>();
        /// <summary>古い版の改変FBXもベースに含める（旧版からの更新用差分を作る）。</summary>
        public bool includePreviousOutputs = true;
        /// <summary>ビルドする版。空なら最新版。</summary>
        public string buildVersion = "";
        public string hdiffOptions = DefaultOptions;
        [Range(0.05f, 1f)] public float sizeWarningRatio = 0.5f;
        /// <summary>ビルドの出力先。空ならこのパッチプロジェクトと同じフォルダ。</summary>
        public string buildFolder = "";
        public string lastBuildPath = "";

        // 0.2.0までの形式（改変ファイル1つ＋ビルド履歴）。読み込み時に versions へ移す。
        [SerializeField, HideInInspector] string version = "";
        [SerializeField, HideInInspector] string releaseNotes = "";
        [SerializeField, HideInInspector] List<LegacyRelease> releases = new List<LegacyRelease>();

        /// <summary>古い順に並べた版（versionsの並び。先頭が最も古く、末尾が最新）。</summary>
        public List<VersionInfo> OrderedVersions() => versions.Where(v => v != null).ToList();

        /// <summary>版の並び順（1から。大きいほど新しい）。マニフェストのversionOrderになる。見つからなければ0。</summary>
        public int OrderOf(VersionInfo v) => OrderedVersions().IndexOf(v) + 1;

        public VersionInfo FindVersion(string v) => versions.FirstOrDefault(x => x != null && x.version == v);

        /// <summary>ビルドする版（buildVersionが空、または見つからなければ最新版）。</summary>
        public VersionInfo BuildTarget()
        {
            var ordered = OrderedVersions();
            if (!string.IsNullOrWhiteSpace(buildVersion))
            {
                var picked = ordered.FirstOrDefault(v => v.version == buildVersion);
                if (picked != null) return picked;
            }
            return ordered.LastOrDefault();
        }

        /// <summary>vより古い版（古い順）。</summary>
        public List<VersionInfo> OlderThan(VersionInfo v)
        {
            var ordered = OrderedVersions();
            var index = ordered.IndexOf(v);
            return index <= 0 ? new List<VersionInfo>() : ordered.Take(index).ToList();
        }

        public void OnBeforeSerialize()
        {
        }

        public void OnAfterDeserialize()
        {
            // 0.7.1までの形式（"versions"）：SemVerの小さい順が古い順だった。その並びで新しい一覧に移す。
            // 旧形式のデータがあるかどうかで判断するため、何度読み込んでも同じ結果になる。
            if (legacyVersions != null && legacyVersions.Count > 0)
            {
                if (versionList.Count == 0)
                    versionList.AddRange(legacyVersions.Where(v => v != null)
                        .Select((v, i) => (v, i))
                        .OrderBy(x => SemVer.TryParse(x.v.version, out var s) ? s : default)
                        .ThenBy(x => x.i)
                        .Select(x => x.v));
                legacyVersions.Clear();
            }
            MigrateLegacyVersions();
        }

        void MigrateLegacyVersions()
        {
            if (versions.Count > 0) return;
            var legacyModified = target?.legacyModifiedPath;
            if (string.IsNullOrEmpty(legacyModified) && (releases == null || releases.Count == 0)) return;

            // 旧形式：ビルド済みの版は履歴だけ（ファイルは指定し直す）、現在の版は改変ファイルを引き継ぐ。
            foreach (var r in releases ?? new List<LegacyRelease>())
            {
                if (string.IsNullOrEmpty(r.version) || r.version == version) continue;
                versions.Add(new VersionInfo
                {
                    version = r.version, notes = r.notes, builtDate = r.date, builtOutputSize = r.outputSize, builtOutputSha256 = r.outputSha256,
                    modifiedPath = LegacyArchivedFile(r.version),
                });
            }
            var current = new VersionInfo { version = string.IsNullOrEmpty(version) ? "1.0.0" : version, modifiedPath = legacyModified, notes = releaseNotes };
            var built = releases?.FirstOrDefault(r => r.version == current.version);
            if (built != null)
            {
                current.builtDate = built.date;
                current.builtOutputSize = built.outputSize;
                current.builtOutputSha256 = built.outputSha256;
            }
            versions.Add(current);
            releases?.Clear();
            if (target != null) target.legacyModifiedPath = "";
        }

        /// <summary>旧形式でビルドのたびに保管していた改変ファイル（FBXPatchArchive/{id}/{version}/）。なければ空。</summary>
        string LegacyArchivedFile(string v)
        {
            try
            {
                var folder = System.IO.Path.Combine("FBXPatchArchive", Services.FpmPaths.Sanitize(string.IsNullOrEmpty(legacyId) ? Id : legacyId), Services.FpmPaths.Sanitize(v));
                if (!System.IO.Directory.Exists(folder)) return "";
                var file = System.IO.Directory.GetFiles(folder).FirstOrDefault();
                return file == null ? "" : file.Replace('\\', '/');
            }
            catch (Exception)
            {
                return "";
            }
        }

        [Serializable]
        sealed class LegacyRelease
        {
            public string version = "";
            public string date = "";
            public string notes = "";
            public long outputSize;
            public string outputSha256 = "";
        }
    }

    [Serializable]
    public sealed class ProductInfo
    {
        public string name = "";
        [Tooltip("Comma separated")] public string versions = "";
        public string url = "";
    }

    [Serializable]
    public sealed class TargetInfo
    {
        public string key = "body";
        public string type = TargetTypes.Fbx;
        /// <summary>出力ファイルの既定名（空ならビルドする版の改変ファイルの名前）。</summary>
        public string outputFileName = "";
        [TextArea(2, 6)] public string importOverridesJson = "";
        public List<string> sourcePrefabPaths = new List<string>();
        public string nameRule = "{SourcePrefab}_{PatchName}";
        public List<RenameInfo> renameMap = new List<RenameInfo>();
        /// <summary>生成するPrefabのマテリアルスロットに設定するマテリアル。</summary>
        public List<MaterialSlotInfo> materialMap = new List<MaterialSlotInfo>();

        /// <summary>（テクスチャ）PNGどうしなら、画像専用の差分を使う。小さくならないときや使えないときは従来の方式で作る。</summary>
        public bool imageDiff = true;
        /// <summary>（画像専用の差分）全チャンネルの差が1以下の画素を、1つ目の元画像に合わせる。</summary>
        public bool ignoreTinyDifferences;

        // 0.2.0までの改変ファイル。PatchProjectの読み込み時に versions へ移す。
        [UnityEngine.Serialization.FormerlySerializedAs("modifiedPath"), SerializeField, HideInInspector]
        internal string legacyModifiedPath = "";
    }

    [Serializable]
    public sealed class RenameInfo
    {
        public string from = "";
        public string to = "";
    }

    /// <summary>
    /// マテリアルスロットの差し替え。レンダラーのパス（FBXのルートから）とスロット番号、またはFBXのマテリアル名で対象を選ぶ。
    /// マテリアルは利用者のプロジェクトにもあるもの（元アバターのマテリアルや、別途配布するもの）を指定する。
    /// </summary>
    [Serializable]
    public sealed class MaterialSlotInfo
    {
        /// <summary>FBXのルートからのレンダラーのパス。空ならすべてのレンダラー。</summary>
        public string rendererPath = "";
        /// <summary>スロット番号。-1ならそのレンダラーのすべてのスロット。</summary>
        public int slot = -1;
        /// <summary>出力FBXがそのスロットに付けているマテリアルの名前。空なら名前で絞らない。</summary>
        public string sourceMaterial = "";
        public Material material;
    }

    /// <summary>元FBX（ベース）の1つの版。</summary>
    [Serializable]
    public sealed class BaseInfo
    {
        public string label = "";
        public string path = "";
        public long size;
        public string sha256 = "";
        public string hintPath = "";
        public string hintFileName = "";
        /// <summary>取り込んだ既存差分（COCOToolsなど）。試し当てに通った場合だけ使う。</summary>
        public string importedDiffPath = "";
        public string importedDiffSha256 = "";
    }

    /// <summary>パッチの1つの版と、その版の改変FBX。ビルドした結果も記録する。</summary>
    [Serializable]
    public sealed class VersionInfo
    {
        /// <summary>バージョンラベル（自由な文字列。「1.2.0」「2024冬」など）。新旧は版の並び（PatchProject.versions）で決める。</summary>
        public string version = "1.0.0";
        /// <summary>この版の改変ファイル。</summary>
        public string modifiedPath = "";
        [TextArea(1, 4)] public string notes = "";

        // ビルドしたときの記録（同じ版で中身が違うビルドを防ぐ。ファイルが無くなっても履歴に使う）。
        public string builtDate = "";
        public long builtOutputSize;
        public string builtOutputSha256 = "";
        public List<DiffSizeInfo> builtDiffs = new List<DiffSizeInfo>();
        /// <summary>ビルドしたときの改変ファイルのハッシュ。空なら出力と同じ（出力＝改変ファイルだった以前の記録）。</summary>
        public string builtSourceSha256 = "";
        /// <summary>画像専用の差分でビルドしたときの、出力の作り方。</summary>
        public ImageRecipe builtImage = new ImageRecipe();

        public bool IsBuilt => !string.IsNullOrEmpty(builtOutputSha256);
    }

    /// <summary>
    /// 画像専用の差分での、改変ファイルから出力ファイル（書き直したPNG）を作る条件。
    /// 同じ条件なら必ず同じファイルになるので、古い版の出力をあとから作り直して、更新用の差分のベースにできる。
    /// </summary>
    [Serializable]
    public sealed class ImageRecipe
    {
        /// <summary>PNGの書き出しの版（PngWriter）。0なら画像専用の差分を使っていない（出力は改変ファイルそのもの）。</summary>
        public int pngWriter;
        /// <summary>無視した差の大きさ（0なら無視していない）。</summary>
        public int tolerance;
        /// <summary>差を無視するときに合わせた元画像のハッシュ。</summary>
        public string referenceSha256 = "";

        public bool IsUsed => pngWriter > 0;
    }

    [Serializable]
    public sealed class DiffSizeInfo
    {
        public string label = "";
        public long size;
    }
}
