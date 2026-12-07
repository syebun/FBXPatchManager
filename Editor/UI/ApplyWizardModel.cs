using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Syebun.FbxPatchManager.Applying;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Detection;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Core.Records;
using Syebun.FbxPatchManager.Core.State;
using Syebun.FbxPatchManager.Importing;
using Syebun.FbxPatchManager.Prefabs;
using Syebun.FbxPatchManager.Services;
using Syebun.FbxPatchManager.Settings;
using UnityEditor;

namespace Syebun.FbxPatchManager.UI
{
    /// <summary>Prefab生成の候補。</summary>
    public sealed class PrefabCandidate
    {
        public string Path;
        public PrefabKind Kind;
        public bool Selected;
        /// <summary>マニフェストの既定に含まれるか。</summary>
        public bool IsDefault;
    }

    /// <summary>
    /// 適用ウィザードの状態と操作。画面（ApplyPanel）から分けておき、テストやパッチ一覧からも使えるようにする。
    /// </summary>
    public sealed class ApplyWizardModel
    {
        /// <summary>既定のパスがなく、見つかった候補がこの数以下なら、すべて選んだ状態で開く。</summary>
        const int AutoSelectLimit = 3;

        public string PatchPath { get; private set; }
        public FbxPatchAsset Asset { get; private set; }
        public PatchManifest Manifest => Asset?.Manifest;
        public PatchTarget Target => Manifest?.Target;

        public TargetDetection Detection { get; private set; }
        public TargetStatus Status { get; private set; }
        public ApplyRecord Record { get; private set; }

        /// <summary>
        /// 適用記録を読み直す。ほかの画面（Prefab生成など）で記録が変わっても、古い記録で「元に戻す」をしないようにする。
        /// </summary>
        public void RefreshRecord()
        {
            if (Manifest == null || Target == null) return;
            FpmServices.Records.Reload();
            Record = FpmServices.Records.FindLatest(Manifest.Id, Target.Key);
        }

        public string Mode;
        public string OutputFolder;
        public string OutputFileName;
        public bool Backup = FpmSettings.BackupByDefault;

        public bool GeneratePrefabs = true;
        public List<PrefabCandidate> PrefabCandidates { get; } = new List<PrefabCandidate>();
        public ObjectMatching Matching = ObjectMatching.ByHierarchy;
        public bool KeepVariantChain;
        public bool ClearBlueprintId = FpmSettings.ClearBlueprintId;

        /// <summary>手動で指定した適用元（自動検出より優先）。</summary>
        public FileMatch ManualSource { get; private set; }

        public static ApplyWizardModel Load(string patchPath)
        {
            var model = new ApplyWizardModel
            {
                PatchPath = patchPath,
                Asset = AssetDatabase.LoadAssetAtPath<FbxPatchAsset>(patchPath),
            };
            if (model.Manifest != null)
            {
                model.Mode = model.Manifest.DefaultMode ?? ApplyModes.Overwrite;
                model.OutputFileName = model.Target.Output.FileName;
                model.OutputFolder = model.Manifest.DefaultOutputFolder;
            }
            return model;
        }

        public bool SupportsPrefabs =>
            Target != null && FpmServices.TargetHandlers.Types.Contains(Target.Type) &&
            FpmServices.TargetHandlers.Get(Target.Type).SupportsPrefabGeneration;

        /// <summary>ベースと出力を探し、状態を判定する。</summary>
        public void Detect()
        {
            if (Manifest == null) return;
            var catalog = FpmServices.CreateCatalog();
            var hasher = FpmServices.CreateHashProvider();
            var handler = FpmServices.TargetHandlers.Get(Target.Type);
            var records = FpmServices.Records;
            records.Reload();
            Record = records.FindLatest(Manifest.Id, Target.Key);

            var extra = records.FindAll(Manifest.Id, Target.Key).Select(r => r.OutputPath);
            Detection = FpmServices.CreateResolver(catalog, hasher).Detect(Manifest, Target, handler.GetCandidateExtensions(Target), extra);
            hasher.Flush();
            Status = PatchStateEvaluator.Evaluate(Detection, Record, catalog);

            // 前回別ファイルで出力していれば、同じ場所へ更新する（GUIDを保ち、生成Prefabの参照が続くように）。
            if (!_outputChosen && Record != null && Record.Mode == ApplyModes.Separate && !string.IsNullOrEmpty(Record.OutputPath))
            {
                OutputFolder = Path.GetDirectoryName(Record.OutputPath)?.Replace('\\', '/');
                OutputFileName = Path.GetFileName(Record.OutputPath);
            }
            if (string.IsNullOrEmpty(OutputFolder)) OutputFolder = DefaultOutputFolder(PatchPath, Manifest.DisplayName);
        }

        /// <summary>利用者が出力先を変えたか（変えていれば、再検出で上書きしない）。</summary>
        bool _outputChosen;

        public void ChooseOutput(string folder, string fileName)
        {
            if (folder != null) OutputFolder = folder;
            if (fileName != null) OutputFileName = fileName;
            _outputChosen = true;
        }

        /// <summary>
        /// 別ファイル出力の既定フォルダ：{パッチパッケージのあるフォルダ}（外部仕様書8.4）。
        /// パッチがAssets配下にない（Packages内など）ときは Assets。displayName は使わない（互換のため引数は残す）。
        /// </summary>
        public static string DefaultOutputFolder(string patchAssetPath, string displayName)
        {
            var folder = Path.GetDirectoryName(patchAssetPath ?? "")?.Replace('\\', '/');
            if (string.IsNullOrEmpty(folder) || !(folder == "Assets" || folder.StartsWith("Assets/", StringComparison.Ordinal))) folder = "Assets";
            return folder;
        }

        /// <summary>Prefab生成の候補を集める（外部仕様書9.1）。既定パスは選んだ状態にする。</summary>
        public void LoadPrefabCandidates()
        {
            PrefabCandidates.Clear();
            var original = PrefabOriginalPath;
            if (!SupportsPrefabs || original == null) return;

            var service = PrefabGenerationService.CreateDefault();
            var defaults = (Target.Prefab?.SourcePrefabPaths ?? new List<string>())
                .Where(p => AssetDatabase.LoadMainAssetAtPath(p) != null).ToList();
            foreach (var p in defaults)
            {
                var kind = service.Classify(p, original);
                if (kind != PrefabKind.None) PrefabCandidates.Add(new PrefabCandidate { Path = p, Kind = kind, Selected = true, IsDefault = true });
            }
            foreach (var p in service.FindCandidates(original))
            {
                if (PrefabCandidates.Any(c => c.Path == p)) continue;
                PrefabCandidates.Add(new PrefabCandidate { Path = p, Kind = service.Classify(p, original) });
            }
            if (defaults.Count == 0 && PrefabCandidates.Count <= AutoSelectLimit)
                foreach (var c in PrefabCandidates) c.Selected = true;
        }

        /// <summary>Prefabが参照している元ファイル。別ファイル出力の適用元、なければ記録の適用元。</summary>
        public string PrefabOriginalPath =>
            SourceFor(ApplyModes.Separate)?.File.AssetPath ??
            (Record != null && Record.Mode == ApplyModes.Separate ? Record.SourcePath : null);

        /// <summary>候補にないPrefabを足す。元ファイルと関係がなければfalse。</summary>
        public bool AddPrefabCandidate(string path)
        {
            var original = PrefabOriginalPath;
            if (original == null || PrefabCandidates.Any(c => c.Path == path)) return false;
            var kind = PrefabGenerationService.CreateDefault().Classify(path, original);
            if (kind == PrefabKind.None) return false;
            PrefabCandidates.Add(new PrefabCandidate { Path = path, Kind = kind, Selected = true });
            return true;
        }

        /// <summary>モードに合った適用元。上書きは旧版の出力から更新できればそれを優先し、別ファイルは元ファイルを優先する。</summary>
        public FileMatch SourceFor(string mode)
        {
            if (ManualSource != null) return ManualSource;
            if (Detection == null) return null;
            var fromHistory = Detection.Matches.FirstOrDefault(m => m.Kind == MatchKind.HistoryOutput && m.Base != null);
            // ヒントの既定パスと一致するもの、ファイル名がヒントと一致するもの、その他の順に選ぶ。
            var fromOriginal = Detection.Matches.FirstOrDefault(m => m.Kind == MatchKind.Base && IsHintPath(m)) ??
                               Detection.Matches.FirstOrDefault(m => m.Kind == MatchKind.Base && m.MatchedByHint) ??
                               Detection.Matches.FirstOrDefault(m => m.Kind == MatchKind.Base);
            return mode == ApplyModes.Overwrite ? fromHistory ?? fromOriginal : fromOriginal ?? fromHistory;
        }

        public FileMatch Source => SourceFor(Mode);

        bool IsHintPath(FileMatch m) =>
            Target.Bases.Any(b => !string.IsNullOrEmpty(b.Hints?.Path) &&
                                  string.Equals(b.Hints.Path, m.File.AssetPath, StringComparison.OrdinalIgnoreCase));

        public bool CanApply => Manifest != null && Source != null && Status != null &&
                                !(Mode == ApplyModes.Overwrite && Status.State == TargetState.Applied && Source.Kind == MatchKind.CurrentOutput);

        public bool CanRevert => Record != null &&
                                 (Record.Mode == ApplyModes.Separate || !string.IsNullOrEmpty(Record.BackupPath));

        /// <summary>別ファイル出力の記録があり、その出力からPrefabだけを作り直せるか。</summary>
        public bool CanGeneratePrefabsOnly => SupportsPrefabs && Record != null && Record.Mode == ApplyModes.Separate &&
                                              AssetDatabase.LoadMainAssetAtPath(Record.OutputPath) != null &&
                                              AssetDatabase.LoadMainAssetAtPath(Record.SourcePath ?? "") != null;

        public bool WillGeneratePrefabs => SupportsPrefabs && Mode == ApplyModes.Separate && GeneratePrefabs && PrefabCandidates.Any(c => c.Selected);

        /// <summary>手動で指定したファイルを照合する。一致しなければE02。</summary>
        public void SetManualSource(string assetPath)
        {
            var file = FpmServices.CreateCatalog().Find(assetPath)
                       ?? throw new FpmException(FpmErrorCode.E06FileAccess, assetPath);
            var sha = Sha256Hasher.ComputeFile(file.FullPath);
            var match = BaseResolver.Classify(Manifest, Target, file, sha, true);
            if (match == null || match.Base == null)
                throw new FpmException(FpmErrorCode.E02BaseMismatch, assetPath);
            ManualSource = match;
        }

        public void ClearManualSource() => ManualSource = null;

        public ApplyRequest BuildRequest(bool showProgress = true) => new ApplyRequest
        {
            PatchFilePath = PatchPath,
            Manifest = Manifest,
            Target = Target,
            Source = Source,
            Mode = Mode,
            OutputFolder = OutputFolder,
            OutputFileName = OutputFileName,
            Backup = Backup,
            ShowProgress = showProgress,
        };

        /// <summary>選んだPrefabから、生成の指示を作る。</summary>
        public PrefabGenerationRequest BuildPrefabRequest(string originalPath, string outputPath)
        {
            var request = PrefabGenerationRequest.FromManifest(Manifest, originalPath, outputPath);
            request.SourcePrefabPaths.AddRange(PrefabCandidates.Where(c => c.Selected).Select(c => c.Path));
            request.Matching = Matching;
            request.KeepVariantChain = KeepVariantChain;
            request.ClearBlueprintId = ClearBlueprintId;
            var record = FindRecord(outputPath);
            if (record != null) request.OverwritablePaths.AddRange(record.GeneratedPrefabPaths);
            return request;
        }

        ApplyRecord FindRecord(string outputPath) =>
            FpmServices.Records.FindAll(Manifest.Id, Target.Key)
                .LastOrDefault(r => string.Equals(r.OutputPath, outputPath, StringComparison.OrdinalIgnoreCase));

        /// <summary>適用し、別ファイル出力ならPrefab生成まで行う。</summary>
        public ResultContent Apply(bool showProgress = true)
        {
            var request = BuildRequest(showProgress);
            var outcome = FpmServices.CreateApplyService().Apply(request);
            var content = new ResultContent { Title = Localization.L.Tr("result.applied", Manifest.DisplayName, Manifest.Version) };
            content.Lines.Add(Localization.L.Tr("result.success", outcome.OutputAssetPath, outcome.Seconds.ToString("0.0")));
            if (!string.IsNullOrEmpty(outcome.BackupPath)) content.Lines.Add(Localization.L.Tr("result.backup", outcome.BackupPath));
            content.Paths.AddRange(outcome.CreatedOrUpdated);
            content.Warnings.AddRange(outcome.Warnings);

            if (request.Mode == ApplyModes.Separate && WillGeneratePrefabs)
                GenerateInto(content, request.Source.File.AssetPath, outcome.OutputAssetPath);
            return content;
        }

        /// <summary>記録された別ファイル出力から、Prefabだけを作り直す（外部仕様書9.6）。</summary>
        public ResultContent GeneratePrefabsOnly()
        {
            var content = new ResultContent { Title = Localization.L.Tr("result.prefabsOnly") };
            GenerateInto(content, Record.SourcePath, Record.OutputPath);
            return content;
        }

        void GenerateInto(ResultContent content, string originalPath, string outputPath)
        {
            var request = BuildPrefabRequest(originalPath, outputPath);
            var reports = PrefabGenerationService.CreateDefault().Generate(request);
            content.Reports.AddRange(reports);
            FpmServices.Records.Reload();
            PrefabGenerationService.AddToRecord(FpmServices.Records, FindRecord(outputPath), request, reports);
        }
    }
}
