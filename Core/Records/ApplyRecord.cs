using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Syebun.FbxPatchManager.Core.Records
{
    /// <summary>適用記録1件（内部設計書5.2）。</summary>
    public sealed class ApplyRecord
    {
        [JsonProperty("patchId")] public string PatchId;
        [JsonProperty("patchVersion")] public string PatchVersion;
        [JsonProperty("targetKey")] public string TargetKey;
        [JsonProperty("baseLabel")] public string BaseLabel;
        [JsonProperty("baseSha256")] public string BaseSha256;
        [JsonProperty("sourcePath")] public string SourcePath;
        [JsonProperty("mode")] public string Mode;
        [JsonProperty("outputPath")] public string OutputPath;
        [JsonProperty("outputGuid")] public string OutputGuid;
        [JsonProperty("backupPath")] public string BackupPath;
        [JsonProperty("sourcePrefabPaths")] public List<string> SourcePrefabPaths = new List<string>();
        [JsonProperty("generatedPrefabPaths")] public List<string> GeneratedPrefabPaths = new List<string>();
        /// <summary>上書きのとき、マテリアルを差し替えた元のPrefabとそのバックアップ（元に戻すときに使う）。</summary>
        [JsonProperty("materialPrefabs")] public List<PrefabBackup> MaterialPrefabs = new List<PrefabBackup>();
        [JsonProperty("appliedAt")] public string AppliedAt;
        [JsonProperty("toolVersion")] public string ToolVersion;
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;
    }

    /// <summary>ツールが書き換えたPrefabの、書き換え前のバックアップ。</summary>
    public sealed class PrefabBackup
    {
        [JsonProperty("path")] public string Path;
        [JsonProperty("backupPath")] public string BackupPath;
        /// <summary>書き換えた直後の内容のハッシュ。元に戻すとき、これと違えば（利用者がその後で変えていれば）戻さない。</summary>
        [JsonProperty("sha256")] public string Sha256;
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;
    }
}
