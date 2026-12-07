using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Records;
using Syebun.FbxPatchManager.Logging;
using Syebun.FbxPatchManager.Services;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.Prefabs
{
    /// <summary>
    /// Prefab生成（外部仕様書9章・内部設計書8章）。元Prefabの種類を判定して生成方式を呼び分け、
    /// 生成物と生成レポートを返す。元Prefabと利用者のシーンは変更しない。
    /// </summary>
    public sealed class PrefabGenerationService
    {
        public IReadOnlyList<IPrefabGenerationStrategy> Strategies { get; }
        public IReadOnlyList<IPrefabFixup> Fixups { get; }
        public IReadOnlyList<IReportCheck> Checks { get; }

        public PrefabGenerationService(IEnumerable<IPrefabGenerationStrategy> strategies, IEnumerable<IPrefabFixup> fixups, IEnumerable<IReportCheck> checks)
        {
            Strategies = strategies.ToList();
            Fixups = fixups.ToList();
            Checks = checks.ToList();
        }

        public static PrefabGenerationService CreateDefault() => new PrefabGenerationService(
            FpmServices.Discover<IPrefabGenerationStrategy>(),
            FpmServices.Discover<IPrefabFixup>(),
            FpmServices.Discover<IReportCheck>());

        /// <summary>元Prefabの種類。どの方式も扱えなければNone。</summary>
        public PrefabKind Classify(string prefabPath, string originalAssetPath) => StrategyFor(prefabPath, originalAssetPath)?.Kind ?? PrefabKind.None;

        IPrefabGenerationStrategy StrategyFor(string prefabPath, string originalAssetPath)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null || PrefabUtility.GetPrefabAssetType(prefab) == PrefabAssetType.Model) return null;
            return Strategies.FirstOrDefault(s => s.CanHandle(prefab, originalAssetPath));
        }

        /// <summary>
        /// 元ファイルを参照しているプロジェクト内のPrefab（生成の候補、外部仕様書9.1）。
        /// AssetDatabase.GetDependenciesの再帰はアバターのPrefabでは遅いため、Prefabのファイルに書かれたGUIDを直接探す。
        /// 元ファイルのGUIDを含むPrefabを見つけたら、そのGUIDも探す対象に加え、多段のVariantまでたどる。
        /// </summary>
        public List<string> FindCandidates(string originalAssetPath)
        {
            var related = new HashSet<string> { AssetDatabase.AssetPathToGUID(originalAssetPath) };
            var remaining = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !p.StartsWith(FpmPaths.TestApplyFolder + "/", StringComparison.Ordinal))
                .ToList();
            var texts = new Dictionary<string, string>();
            var found = new List<string>();
            bool changed;
            do
            {
                changed = false;
                foreach (var path in remaining.ToList())
                {
                    var text = ReadText(texts, path);
                    if (text == null || !related.Any(g => text.IndexOf(g, StringComparison.Ordinal) >= 0)) continue;
                    found.Add(path);
                    remaining.Remove(path);
                    related.Add(AssetDatabase.AssetPathToGUID(path));
                    changed = true;
                }
            } while (changed);

            return found.Where(p => Classify(p, originalAssetPath) != PrefabKind.None).OrderBy(p => p, StringComparer.Ordinal).ToList();
        }

        static string ReadText(Dictionary<string, string> cache, string path)
        {
            if (cache.TryGetValue(path, out var text)) return text;
            try
            {
                text = File.ReadAllText(FpmPaths.ToFull(path));
            }
            catch (IOException)
            {
                text = null;
            }
            cache[path] = text;
            return text;
        }

        /// <summary>生成する。1つの元Prefabが失敗しても、残りは続ける（失敗はレポートのErrorに入る）。</summary>
        public List<PrefabReport> Generate(PrefabGenerationRequest request)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(request.OutputAssetPath) == null)
                throw new FpmException(FpmErrorCode.E06FileAccess, "output model not found: " + request.OutputAssetPath);

            var pipeline = new PrefabPipeline(Fixups, Checks);
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var reports = new List<PrefabReport>();
            foreach (var source in request.SourcePrefabPaths.Distinct())
            {
                var report = new PrefabReport { SourcePrefabPath = source };
                reports.Add(report);
                try
                {
                    var strategy = StrategyFor(source, request.OriginalAssetPath)
                                   ?? throw new FpmException(FpmErrorCode.E07ManifestInvalid, "not related to the original: " + source);
                    // Unityは、見つからないスクリプトを含むPrefabを保存できない。保存の段階で分かりにくく失敗する前に、
                    // どのオブジェクトか、何をすればよいかを知らせる。
                    var missing = ObjectsWithMissingScripts(source);
                    if (missing.Count > 0)
                    {
                        report.Error = Localization.L.Tr("report.missingScripts", string.Join(", ", missing));
                        FpmLog.Error($"prefab generation skipped (missing scripts): {source}: {string.Join(", ", missing)}");
                        continue;
                    }
                    var context = new PrefabGenerationContext(request, source)
                    {
                        Kind = strategy.Kind,
                        DestinationFor = s => DestinationFor(request, s, reserved),
                    };
                    context.DestinationPath = context.DestinationFor(source);
                    report.Kind = strategy.Kind;
                    strategy.Generate(context, pipeline, report);
                    report.GeneratedPrefabPath = context.DestinationPath;
                    FpmLog.Info($"prefab generated: {source} -> {context.DestinationPath} ({strategy.Kind}, warnings {report.Warnings.Count})");
                }
                catch (Exception e)
                {
                    report.Error = e is FpmException f ? $"{f.ShortCode}: {f.Detail}" : e.Message;
                    FpmLog.Error($"prefab generation failed: {source}: {e.Message}");
                }
            }
            AssetDatabase.SaveAssets();
            return reports;
        }

        /// <summary>見つからないスクリプト（Missing Script）を持つオブジェクトの名前。入れ子のPrefabの中も調べる。</summary>
        public static List<string> ObjectsWithMissingScripts(string prefabPath)
        {
            var result = new List<string>();
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (root == null) return result;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) > 0 && !result.Contains(t.name)) result.Add(t.name);
            }
            return result;
        }

        /// <summary>生成先のパス。同名の生成物があれば、上書きしてよいもの以外は別名にする。</summary>
        public static string DestinationFor(PrefabGenerationRequest request, string sourcePrefabPath, ISet<string> reserved = null)
        {
            var folder = string.IsNullOrEmpty(request.DestinationFolder)
                ? Path.GetDirectoryName(request.OutputAssetPath)?.Replace('\\', '/')
                : request.DestinationFolder.TrimEnd('/');
            EnsureFolder(folder);

            var name = (string.IsNullOrWhiteSpace(request.NameRule) ? PrefabGenerationRequest.DefaultNameRule : request.NameRule)
                .Replace("{SourcePrefab}", Path.GetFileNameWithoutExtension(sourcePrefabPath))
                .Replace("{PatchName}", request.PatchName ?? "")
                .Replace("{Version}", request.PatchVersion ?? "")
                .Replace("{OutputName}", Path.GetFileNameWithoutExtension(request.OutputAssetPath));
            name = FpmPaths.Sanitize(name).Trim();
            if (string.IsNullOrEmpty(name)) name = Path.GetFileNameWithoutExtension(sourcePrefabPath) + "_patched";

            var path = $"{folder}/{name}.prefab";
            var taken = string.Equals(path, sourcePrefabPath, StringComparison.OrdinalIgnoreCase) ||
                        (reserved != null && reserved.Contains(path)) ||
                        (File.Exists(FpmPaths.ToFull(path)) && !request.OverwritablePaths.Contains(path, StringComparer.OrdinalIgnoreCase));
            if (taken) path = UniquePath(path, reserved);
            reserved?.Add(path);
            return path;
        }

        static string UniquePath(string path, ISet<string> reserved)
        {
            var dir = Path.GetDirectoryName(path)?.Replace('\\', '/');
            var stem = Path.GetFileNameWithoutExtension(path);
            for (var i = 1; i < 1000; i++)
            {
                var candidate = $"{dir}/{stem} {i}.prefab";
                if (!File.Exists(FpmPaths.ToFull(candidate)) && (reserved == null || !reserved.Contains(candidate))) return candidate;
            }
            return AssetDatabase.GenerateUniqueAssetPath(path);
        }

        static void EnsureFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;
            var parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        /// <summary>生成物を適用記録に加える（元に戻すときに一緒に消すため）。</summary>
        public static void AddToRecord(ApplyRecordStore store, ApplyRecord record, PrefabGenerationRequest request, IEnumerable<PrefabReport> reports)
        {
            if (record == null) return;
            foreach (var source in request.SourcePrefabPaths)
                if (!record.SourcePrefabPaths.Contains(source)) record.SourcePrefabPaths.Add(source);
            foreach (var r in reports.Where(r => r.Succeeded))
                foreach (var p in new[] { r.GeneratedPrefabPath }.Concat(r.AdditionalGeneratedPaths))
                    if (!record.GeneratedPrefabPaths.Contains(p)) record.GeneratedPrefabPaths.Add(p);
            store.Upsert(record);
        }
    }
}
