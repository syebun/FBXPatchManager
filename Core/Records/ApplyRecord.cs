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
        [JsonProperty("appliedAt")] public string AppliedAt;
        [JsonProperty("toolVersion")] public string ToolVersion;
        [JsonExtensionData] public IDictionary<string, JToken> ExtensionData;
    }
}
