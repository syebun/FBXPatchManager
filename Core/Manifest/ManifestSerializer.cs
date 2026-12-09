using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Syebun.FbxPatchManager.Core.Hashing;

namespace Syebun.FbxPatchManager.Core.Manifest
{
    /// <summary>マニフェストの読み書きと検証。</summary>
    public static class ManifestSerializer
    {
        static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Ignore,
            Formatting = Formatting.Indented,
        };

        /// <summary>読み込んで検証する。違反があればE05またはE07を投げる。</summary>
        public static PatchManifest Deserialize(string json)
        {
            PatchManifest manifest;
            try
            {
                manifest = JsonConvert.DeserializeObject<PatchManifest>(json, Settings);
            }
            catch (JsonException e)
            {
                throw new FpmException(FpmErrorCode.E07ManifestInvalid, "manifest.json is not valid JSON: " + e.Message, e);
            }
            if (manifest == null) throw new FpmException(FpmErrorCode.E07ManifestInvalid, "manifest.json is empty");
            Validate(manifest);
            return manifest;
        }

        public static string Serialize(PatchManifest manifest) => JsonConvert.SerializeObject(manifest, Settings);

        /// <summary>検証する。複数の違反はまとめて1つの例外にする。</summary>
        public static void Validate(PatchManifest m)
        {
            if (m.FormatVersion < ToolInfo.MinSupportedFormatVersion || m.FormatVersion > ToolInfo.MaxSupportedFormatVersion)
                throw new FpmException(FpmErrorCode.E07ManifestInvalid, "unsupported formatVersion: " + m.FormatVersion);

            if (ToolInfo.IsVersionKnown && SemVer.TryParse(m.MinToolVersion, out var min) && SemVer.TryParse(ToolInfo.Version, out var current) &&
                current.CompareTo(min) < 0)
                throw new FpmException(FpmErrorCode.E05ToolTooOld, $"requires {m.MinToolVersion}, current {ToolInfo.Version}");

            var errors = new List<string>();
            Require(errors, !string.IsNullOrWhiteSpace(m.Id), "id is required");
            Require(errors, !string.IsNullOrWhiteSpace(m.DisplayName), "displayName is required");
            Require(errors, PatchVersions.IsValidLabel(m.Version), "version must be a non-empty label (max " + PatchVersions.MaxLabelLength + " chars, no line breaks)");
            Require(errors, m.VersionOrder == null || m.VersionOrder >= 1, "versionOrder must be >= 1");
            Require(errors, string.IsNullOrEmpty(m.MinToolVersion) || SemVer.TryParse(m.MinToolVersion, out _),
                "minToolVersion must be SemVer");
            Require(errors, m.DefaultMode == null || m.DefaultMode == ApplyModes.Overwrite || m.DefaultMode == ApplyModes.Separate,
                "defaultMode must be overwrite or separate");
            Require(errors, m.Targets != null && m.Targets.Count == 1, "targets must have exactly one element");

            if (m.Targets != null)
                foreach (var t in m.Targets)
                    ValidateTarget(errors, t);

            if (m.History != null)
                foreach (var h in m.History)
                    Require(errors, Sha256Hasher.IsValidHex(h.OutputSha256), $"history {h.Version}: outputSha256 is invalid");

            if (errors.Count > 0)
                throw new FpmException(FpmErrorCode.E07ManifestInvalid, string.Join("; ", errors));
        }

        static void ValidateTarget(List<string> errors, PatchTarget t)
        {
            var name = "target " + (t?.Key ?? "?");
            if (t == null)
            {
                errors.Add("target is null");
                return;
            }
            Require(errors, !string.IsNullOrWhiteSpace(t.Key), name + ": key is required");
            Require(errors, t.Type == TargetTypes.Fbx || t.Type == TargetTypes.Texture, name + ": type must be fbx or texture");
            Require(errors, t.Prefab == null || t.Type == TargetTypes.Fbx, name + ": prefab is allowed only for fbx");
            Require(errors, t.Output != null && !string.IsNullOrWhiteSpace(t.Output.FileName), name + ": output.fileName is required");
            Require(errors, t.Output != null && IsSafeFileName(t.Output.FileName), name + ": output.fileName is not a safe file name");
            Require(errors, t.Output != null && Sha256Hasher.IsValidHex(t.Output.Sha256), name + ": output.sha256 is invalid");
            if (t.Prefab?.MaterialMap != null)
                for (var i = 0; i < t.Prefab.MaterialMap.Count; i++)
                    ValidateMaterialAssignment(errors, $"{name} materialMap[{i}]", t.Prefab.MaterialMap[i]);
            Require(errors, t.Bases != null && t.Bases.Count > 0, name + ": bases is empty");
            if (t.Bases == null) return;
            foreach (var b in t.Bases)
            {
                var bn = name + " base " + (b?.Label ?? "?");
                if (b == null) continue;
                Require(errors, Sha256Hasher.IsValidHex(b.Sha256), bn + ": sha256 is invalid");
                Require(errors, b.Kind == BaseKinds.Original || b.Kind == BaseKinds.PreviousOutput, bn + ": kind is invalid");
                Require(errors, b.Diff != null && IsSafeEntryPath(b.Diff.Path), bn + ": diff.path is invalid");
                Require(errors, b.Diff != null && Sha256Hasher.IsValidHex(b.Diff.Sha256), bn + ": diff.sha256 is invalid");
            }
        }

        static void ValidateMaterialAssignment(List<string> errors, string name, MaterialAssignment a)
        {
            if (a == null)
            {
                errors.Add(name + " is null");
                return;
            }
            Require(errors, !string.IsNullOrWhiteSpace(a.RendererPath) || !string.IsNullOrWhiteSpace(a.SourceMaterial),
                name + ": rendererPath or sourceMaterial is required");
            Require(errors, a.Slot == null || (a.Slot >= 0 && !string.IsNullOrWhiteSpace(a.RendererPath)),
                name + ": slot must be >= 0 and needs rendererPath");
            Require(errors, a.Material != null && (!string.IsNullOrWhiteSpace(a.Material.Guid) || !string.IsNullOrWhiteSpace(a.Material.Path)),
                name + ": material.guid or material.path is required");
            Require(errors, a.Material?.Path == null || a.Material.Path.Replace('\\', '/').StartsWith("Assets/", System.StringComparison.Ordinal) || a.Material.Path.Replace('\\', '/').StartsWith("Packages/", System.StringComparison.Ordinal),
                name + ": material.path must start with Assets/ or Packages/");
        }

        /// <summary>パッケージ内のパスとして安全か（絶対パス・上位ディレクトリ参照・バックスラッシュを拒否）。</summary>
        public static bool IsSafeEntryPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            if (path.Contains("\\") || path.StartsWith("/") || path.Contains(":")) return false;
            foreach (var part in path.Split('/'))
                if (part.Length == 0 || part == "." || part == "..") return false;
            return true;
        }

        public static bool IsSafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            return name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) < 0 && name != "." && name != ".." &&
                   name.IndexOf('/') < 0 && name.IndexOf('\\') < 0;
        }

        static void Require(List<string> errors, bool condition, string message)
        {
            if (!condition) errors.Add(message);
        }
    }
}
