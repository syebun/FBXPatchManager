using System;
using System.Collections.Generic;
using System.Linq;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Core.Records;
using Syebun.FbxPatchManager.Importing;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Prefabs;
using Syebun.FbxPatchManager.Services;
using Syebun.FbxPatchManager.Settings;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.UI
{
    /// <summary>生成する元Prefabと、それが参照している元FBX（自動判定、複数あれば選べる）。</summary>
    public sealed class PrefabSource
    {
        public string PrefabPath;
        /// <summary>このPrefabが参照しているFBXのうち、生成に使えるもの。出力FBXに似ている順。</summary>
        public List<string> Originals = new List<string>();
        public int OriginalIndex;
        public PrefabKind Kind;
        public bool Selected = true;
        /// <summary>パッチの既定の元Prefabか。</summary>
        public bool IsDefault;

        public string Original => OriginalIndex >= 0 && OriginalIndex < Originals.Count ? Originals[OriginalIndex] : null;
    }

    /// <summary>
    /// 出力FBXとPrefabを指定してPrefabだけを生成する（外部仕様書9.7）。元FBXは指定させず、
    /// 各Prefabが参照しているFBXのうち、出力FBXと階層がいちばん近いものを使う（変えることもできる）。
    /// 出力FBXが本ツールの適用記録にあれば、その元FBXを優先し、パッチを補い、生成物を記録に加える。
    /// </summary>
    public sealed class PrefabGeneratorModel
    {
        /// <summary>パッチを指定しないときの生成名の規則。</summary>
        public const string DefaultNameRuleWithoutPatch = "{SourcePrefab}_{OutputName}";

        public string OutputPath { get; private set; }
        /// <summary>規則（生成名・名前変更の対応表・既定の元Prefab）を借りるパッチ。任意。</summary>
        public FbxPatchAsset Patch { get; private set; }
        /// <summary>Patchのアセットのパス。.fbxpatchが取り込み直されたとき、新しいアセットを読み直すのに使う。</summary>
        public string PatchPath { get; private set; }
        public List<PrefabSource> Sources { get; } = new List<PrefabSource>();

        public string NameRule = DefaultNameRuleWithoutPatch;
        /// <summary>生成先フォルダ。空なら出力FBXと同じフォルダ。</summary>
        public string DestinationFolder = "";
        public ObjectMatching Matching = ObjectMatching.ByHierarchy;
        public bool KeepVariantChain;
        public bool ClearBlueprintId = FpmSettings.ClearBlueprintId;
        public bool FixBlendShapeIndices = FpmSettings.FixBlendShapeIndices;

        /// <summary>出力FBXに対応する適用記録（別ファイル出力）。なければnull。</summary>
        public ApplyRecord Record => FindRecord(OutputPath);

        PatchManifest Manifest => Patch != null ? Patch.Manifest : null;

        /// <summary>
        /// 出力FBXを決める。適用記録にあれば、パッチが空のときに補い、記録の元FBXを参照しているPrefabを候補に加える
        /// （記録の元Prefabは選んだ状態）。Prefabごとの元FBXは選び直す。
        /// </summary>
        public void SetOutput(string path)
        {
            OutputPath = string.IsNullOrEmpty(path) ? null : path;
            var record = Record;
            if (record != null)
            {
                if (Patch == null) SetPatch(FindPatch(record.PatchId));
                if (IsModel(record.SourcePath))
                {
                    foreach (var p in PrefabGenerationService.CreateDefault().FindCandidates(record.SourcePath))
                        AddSource(p, record.SourcePrefabPaths.Contains(p));
                }
            }
            foreach (var s in Sources) Resolve(s);
        }

        /// <summary>パッチを決める（nullで解除）。生成名の規則をそのパッチの既定に戻し、パッチの既定の元Prefabを加える。</summary>
        public void SetPatch(FbxPatchAsset patch)
        {
            Patch = patch != null && patch.Manifest != null ? patch : null;
            PatchPath = Patch != null ? AssetDatabase.GetAssetPath(Patch) : null;
            var rule = Manifest?.Target?.Prefab;
            NameRule = Patch == null ? DefaultNameRuleWithoutPatch
                : string.IsNullOrWhiteSpace(rule?.NameRule) ? PrefabGenerationRequest.DefaultNameRule : rule.NameRule;
            foreach (var p in rule?.SourcePrefabPaths ?? new List<string>())
            {
                if (AssetDatabase.LoadMainAssetAtPath(p) == null) continue;
                AddSource(p, true);
                var s = Sources.FirstOrDefault(x => x.PrefabPath == p);
                if (s != null) s.IsDefault = true;
            }
        }

        /// <summary>
        /// 使っているパッチの.fbxpatchが取り込み直された（上書きされた）とき、新しいアセットに差し替える。
        /// 生成名の規則や選んだPrefabはそのままにする。削除・移動されていればパッチを外す。
        /// </summary>
        public void ReloadPatch(IEnumerable<string> changedPaths)
        {
            if (string.IsNullOrEmpty(PatchPath) || !changedPaths.Contains(PatchPath, System.StringComparer.OrdinalIgnoreCase)) return;
            var asset = AssetDatabase.LoadAssetAtPath<FbxPatchAsset>(PatchPath);
            Patch = asset != null && asset.Manifest != null ? asset : null;
            if (Patch == null) PatchPath = null;
        }

        /// <summary>
        /// Prefabを加える（既にあれば選ぶ）。モデルや、生成に使えるFBXを参照していないPrefabはfalse。
        /// </summary>
        public bool AddSource(string prefabPath, bool selected = true)
        {
            if (!IsPrefab(prefabPath)) return false;
            var existing = Sources.FirstOrDefault(s => s.PrefabPath == prefabPath);
            if (existing != null)
            {
                existing.Selected |= selected;
                return existing.Original != null;
            }
            var source = new PrefabSource { PrefabPath = prefabPath, Selected = selected };
            Resolve(source);
            if (source.Originals.Count == 0) return false;
            Sources.Add(source);
            return true;
        }

        public void RemoveSource(PrefabSource source) => Sources.Remove(source);

        /// <summary>実行できない理由（Localizationのキー）。実行できればnull。</summary>
        public string Problem
        {
            get
            {
                if (OutputPath == null) return "prefabGen.needOutput";
                if (!IsModel(OutputPath)) return "prefabGen.notModel";
                if (!Sources.Any(s => s.Selected)) return "prefabGen.needPrefab";
                if (Sources.Any(s => s.Selected && s.Original == null)) return "prefabGen.noOriginal";
                return null;
            }
        }

        /// <summary>選んだPrefabを元FBXごとにまとめた生成依頼。</summary>
        public List<PrefabGenerationRequest> BuildRequests()
        {
            var record = Record;
            var requests = new List<PrefabGenerationRequest>();
            foreach (var group in Sources.Where(s => s.Selected && s.Original != null).GroupBy(s => s.Original))
            {
                var request = PrefabGenerationRequest.FromManifest(Manifest, group.Key, OutputPath);
                request.NameRule = string.IsNullOrWhiteSpace(NameRule) ? DefaultNameRuleWithoutPatch : NameRule;
                request.DestinationFolder = string.IsNullOrWhiteSpace(DestinationFolder) ? null : DestinationFolder.Trim().TrimEnd('/');
                request.SourcePrefabPaths.AddRange(group.Select(s => s.PrefabPath));
                request.Matching = Matching;
                request.KeepVariantChain = KeepVariantChain;
                request.ClearBlueprintId = ClearBlueprintId;
                request.FixBlendShapeIndices = FixBlendShapeIndices;
                if (record != null) request.OverwritablePaths.AddRange(record.GeneratedPrefabPaths);
                requests.Add(request);
            }
            return requests;
        }

        /// <summary>生成する。出力FBXが適用記録にあれば、生成物を記録に加える（元に戻すときに一緒に消える）。</summary>
        public ResultContent Generate()
        {
            var problem = Problem;
            if (problem != null) throw new InvalidOperationException(L.Tr(problem));
            var content = new ResultContent { Title = L.Tr("result.prefabsOnly") };
            content.Lines.Add(L.Tr("prefabGen.resultOutput", OutputPath));
            var service = PrefabGenerationService.CreateDefault();
            var recorded = false;
            foreach (var request in BuildRequests())
            {
                content.Lines.Add(L.Tr("prefabGen.resultOriginal", request.OriginalAssetPath, request.SourcePrefabPaths.Count));
                var reports = service.Generate(request);
                content.Reports.AddRange(reports);
                FpmServices.Records.Reload();
                var record = Record;
                if (record == null) continue;
                PrefabGenerationService.AddToRecord(FpmServices.Records, record, request, reports);
                recorded = true;
            }
            if (recorded) content.Lines.Add(L.Tr("prefabGen.recorded"));
            return content;
        }

        /// <summary>Prefabが参照しているFBXから、生成に使える元FBXを集め、出力FBXに近い順に並べる。</summary>
        void Resolve(PrefabSource source)
        {
            var service = PrefabGenerationService.CreateDefault();
            var models = AssetDatabase.GetDependencies(source.PrefabPath, true)
                .Where(p => !string.Equals(p, OutputPath, StringComparison.OrdinalIgnoreCase) && IsModel(p))
                .Where(p => service.Classify(source.PrefabPath, p) != PrefabKind.None)
                .ToList();
            var preferred = Record?.SourcePath;
            var outputPaths = TransformPaths(OutputPath);
            source.Originals = models
                .OrderByDescending(p => string.Equals(p, preferred, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(p => outputPaths == null ? 0 : TransformPaths(p)?.Count(outputPaths.Contains) ?? 0)
                .ThenBy(p => p, StringComparer.Ordinal)
                .ToList();
            source.OriginalIndex = 0;
            source.Kind = source.Original != null ? service.Classify(source.PrefabPath, source.Original) : PrefabKind.None;
        }

        /// <summary>選んだ元FBXを変える。</summary>
        public void SetOriginalIndex(PrefabSource source, int index)
        {
            source.OriginalIndex = Math.Max(0, Math.Min(index, source.Originals.Count - 1));
            source.Kind = source.Original != null ? PrefabGenerationService.CreateDefault().Classify(source.PrefabPath, source.Original) : PrefabKind.None;
        }

        static HashSet<string> TransformPaths(string modelPath)
        {
            if (string.IsNullOrEmpty(modelPath)) return null;
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (go == null) return null;
            return new HashSet<string>(go.GetComponentsInChildren<Transform>(true).Select(t => HierarchyPaths.Of(t, go.transform)));
        }

        /// <summary>モデル（FBXなど）のアセットか。</summary>
        public static bool IsModel(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            return go != null && PrefabUtility.GetPrefabAssetType(go) == PrefabAssetType.Model;
        }

        /// <summary>モデル以外のPrefabアセットか。</summary>
        public static bool IsPrefab(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) return false;
            return AssetDatabase.LoadAssetAtPath<GameObject>(path) != null;
        }

        static ApplyRecord FindRecord(string outputPath)
        {
            if (string.IsNullOrEmpty(outputPath)) return null;
            return FpmServices.Records.Records.LastOrDefault(r =>
                r.Mode == ApplyModes.Separate && string.Equals(r.OutputPath, outputPath, StringComparison.OrdinalIgnoreCase));
        }

        static FbxPatchAsset FindPatch(string patchId)
        {
            if (string.IsNullOrEmpty(patchId)) return null;
            return AssetDatabase.FindAssets("t:" + nameof(FbxPatchAsset))
                .Select(g => AssetDatabase.LoadAssetAtPath<FbxPatchAsset>(AssetDatabase.GUIDToAssetPath(g)))
                .FirstOrDefault(a => a != null && a.PatchId == patchId && a.Manifest != null);
        }
    }
}
