using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Syebun.FbxPatchManager.Core.Manifest
{
    // マニフェストのデータモデル（内部設計書5.1）。
    // 未知の項目は ExtensionData に残し、書き戻すときに消さない。

    public sealed class PatchManifest
    {
        [JsonProperty("formatVersion")] public int FormatVersion = 1;
        [JsonProperty("id")] public string Id;
        [JsonProperty("displayName")] public string DisplayName;
        /// <summary>バージョンラベル（自由な文字列）。新旧はVersionOrderで決める（PatchVersions）。</summary>
        [JsonProperty("version")] public string Version;
        /// <summary>版の並び順（配布者のプロジェクトでの順番。1から、大きいほど新しい）。古いパッチにはない。</summary>
        [JsonProperty("versionOrder")] public int? VersionOrder;
        [JsonProperty("author")] public string Author;
        [JsonProperty("url")] public string Url;
        /// <summary>WebのREADME（http/https）。同梱のREADME.mdと併用できる。開けないURLは無視する（WebLink）。</summary>
        [JsonProperty("readmeUrl")] public string ReadmeUrl;
        [JsonProperty("minToolVersion")] public string MinToolVersion;
        [JsonProperty("releaseNotes")] public string ReleaseNotes;
        [JsonProperty("requiredProducts")] public List<RequiredProduct> RequiredProducts = new List<RequiredProduct>();
        [JsonProperty("defaultMode")] public string DefaultMode;
        [JsonProperty("defaultOutputFolder")] public string DefaultOutputFolder;
        [JsonProperty("targets")] public List<PatchTarget> Targets = new List<PatchTarget>();
        [JsonProperty("history")] public List<HistoryEntry> History = new List<HistoryEntry>();
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;

        /// <summary>初版はターゲットが1つだけ。</summary>
        [JsonIgnore] public PatchTarget Target => Targets != null && Targets.Count > 0 ? Targets[0] : null;
    }

    public sealed class RequiredProduct
    {
        [JsonProperty("name")] public string Name;
        [JsonProperty("versions")] public List<string> Versions = new List<string>();
        [JsonProperty("url")] public string Url;
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;
    }

    public static class TargetTypes
    {
        public const string Fbx = "fbx";
        public const string Texture = "texture";
    }

    public static class ApplyModes
    {
        public const string Overwrite = "overwrite";
        public const string Separate = "separate";
    }

    public static class BaseKinds
    {
        public const string Original = "original";
        public const string PreviousOutput = "previousOutput";
    }

    public sealed class PatchTarget
    {
        [JsonProperty("key")] public string Key;
        [JsonProperty("type")] public string Type;
        [JsonProperty("output")] public OutputInfo Output;
        [JsonProperty("bases")] public List<PatchBase> Bases = new List<PatchBase>();
        [JsonProperty("importOverrides")] public JObject ImportOverrides;
        [JsonProperty("prefab")] public PrefabRule Prefab;
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;
    }

    public sealed class OutputInfo
    {
        [JsonProperty("fileName")] public string FileName;
        [JsonProperty("size")] public long Size;
        [JsonProperty("sha256")] public string Sha256;
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;
    }

    public sealed class PatchBase
    {
        [JsonProperty("label")] public string Label;
        [JsonProperty("kind")] public string Kind = BaseKinds.Original;
        [JsonProperty("size")] public long Size;
        [JsonProperty("sha256")] public string Sha256;
        [JsonProperty("diff")] public DiffEntry Diff;
        [JsonProperty("hints")] public BaseHints Hints;
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;
    }

    public sealed class DiffEntry
    {
        [JsonProperty("path")] public string Path;
        [JsonProperty("size")] public long Size;
        [JsonProperty("sha256")] public string Sha256;
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;
    }

    public sealed class BaseHints
    {
        [JsonProperty("path")] public string Path;
        [JsonProperty("fileName")] public string FileName;
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;
    }

    public sealed class PrefabRule
    {
        [JsonProperty("sourcePrefabPaths")] public List<string> SourcePrefabPaths = new List<string>();
        [JsonProperty("nameRule")] public string NameRule;
        [JsonProperty("renameMap")] public List<RenameEntry> RenameMap = new List<RenameEntry>();
        /// <summary>生成するPrefabのマテリアルスロットに設定するマテリアル（配布者の指定）。</summary>
        [JsonProperty("materialMap")] public List<MaterialAssignment> MaterialMap = new List<MaterialAssignment>();
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;
    }

    /// <summary>
    /// マテリアルスロットの差し替え。対象のスロットは次のどちらか、または両方で絞り込む。
    /// ・rendererPath（FBXのルートからのパス）と slot（番号。省略するとそのレンダラーの全スロット）
    /// ・sourceMaterial（出力FBXがそのスロットに付けているマテリアルの名前）
    /// マテリアルは利用者のプロジェクトにある前提で、GUID → パス → 名前の順で探す。
    /// </summary>
    public sealed class MaterialAssignment
    {
        [JsonProperty("rendererPath")] public string RendererPath;
        [JsonProperty("slot")] public int? Slot;
        [JsonProperty("sourceMaterial")] public string SourceMaterial;
        [JsonProperty("material")] public MaterialReference Material;
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;
    }

    /// <summary>利用者のプロジェクトにあるアセットへの参照。</summary>
    public sealed class MaterialReference
    {
        [JsonProperty("guid")] public string Guid;
        [JsonProperty("path")] public string Path;
        [JsonProperty("name")] public string Name;
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;
    }

    public sealed class RenameEntry
    {
        [JsonProperty("from")] public string From;
        [JsonProperty("to")] public string To;
    }

    public sealed class HistoryEntry
    {
        [JsonProperty("version")] public string Version;
        [JsonProperty("outputSize")] public long OutputSize;
        [JsonProperty("outputSha256")] public string OutputSha256;
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;
    }
}
