using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Syebun.FbxPatchManager.Applying;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Detection;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Core.Package;
using Syebun.FbxPatchManager.Core.Records;
using Syebun.FbxPatchManager.Prefabs;
using Syebun.FbxPatchManager.Services;
using UnityEditor;

namespace Syebun.FbxPatchManager.Creator.Building
{
    /// <summary>
    /// テスト適用（外部仕様書7.6）。ビルドしたパッケージを Assets/FBXPatchManagerTest/ へ別ファイルで当て、
    /// 指定の元PrefabからPrefab生成まで行う。利用者と同じ処理（ApplyService・PrefabGenerationService）を使う。
    /// </summary>
    public static class TestApplyService
    {
        public sealed class Result
        {
            public ApplyOutcome Apply;
            public List<PrefabReport> Prefabs = new List<PrefabReport>();
        }

        public static Result Run(PatchProject project, string packagePath)
        {
            PatchManifest manifest;
            using (var package = PatchPackage.Open(packagePath)) manifest = package.Manifest;
            var target = manifest.Target;
            var source = FindSource(project, manifest, target)
                         ?? throw new FpmException(FpmErrorCode.E01BaseNotFound, Localization.L.Tr("creator.test.noBaseInAssets"));

            var outcome = FpmServices.CreateApplyService().Apply(new ApplyRequest
            {
                PatchFilePath = packagePath,
                Manifest = manifest,
                Target = target,
                Source = source,
                Mode = ApplyModes.Separate,
                OutputFolder = FpmPaths.TestApplyFolder,
                OutputFileName = target.Output.FileName,
                Backup = false,
                ShowProgress = true,
            });
            var result = new Result { Apply = outcome };

            var prefabs = (target.Prefab?.SourcePrefabPaths ?? new List<string>())
                .Where(p => AssetDatabase.LoadMainAssetAtPath(p) != null).ToList();
            if (target.Type == TargetTypes.Fbx && prefabs.Count > 0)
            {
                var request = PrefabGenerationRequest.FromManifest(manifest, source.File.AssetPath, outcome.OutputAssetPath);
                request.SourcePrefabPaths.AddRange(prefabs);
                request.DestinationFolder = FpmPaths.TestApplyFolder;
                var record = FpmServices.Records.FindAll(manifest.Id, target.Key).LastOrDefault(r => r.OutputPath == outcome.OutputAssetPath);
                if (record != null) request.OverwritablePaths.AddRange(record.GeneratedPrefabPaths);
                result.Prefabs = PrefabGenerationService.CreateDefault().Generate(request);
                PrefabGenerationService.AddToRecord(FpmServices.Records, record, request, result.Prefabs);
            }
            return result;
        }

        /// <summary>登録した元ファイルのうち、Assets配下にあるもの（なければプロジェクト内を検出）を適用元にする。</summary>
        static FileMatch FindSource(PatchProject project, PatchManifest manifest, PatchTarget target)
        {
            var catalog = FpmServices.CreateCatalog();
            foreach (var b in project.bases.Where(b => CreatorPaths.IsAssetPath(b.path)))
            {
                var file = catalog.Find(b.path);
                if (file == null) continue;
                var match = BaseResolver.Classify(manifest, target, file, Sha256Hasher.ComputeFile(file.FullPath), true);
                if (match?.Base != null && match.Kind == MatchKind.Base) return match;
            }
            var handler = FpmServices.TargetHandlers.Get(target.Type);
            var detection = FpmServices.CreateResolver(catalog, FpmServices.CreateHashProvider())
                .Detect(manifest, target, handler.GetCandidateExtensions(target));
            return detection.Matches.FirstOrDefault(m => m.Kind == MatchKind.Base &&
                                                         !m.File.AssetPath.StartsWith(FpmPaths.TestApplyFolder + "/", StringComparison.Ordinal));
        }

        /// <summary>テストの生成物（フォルダごと）と、その適用記録を消す。</summary>
        public static void Cleanup()
        {
            var store = FpmServices.Records;
            store.Reload();
            foreach (var r in store.Records.Where(r => r.OutputPath != null &&
                                                       r.OutputPath.StartsWith(FpmPaths.TestApplyFolder + "/", StringComparison.Ordinal)).ToList())
                store.Remove(r);
            if (AssetDatabase.IsValidFolder(FpmPaths.TestApplyFolder)) AssetDatabase.DeleteAsset(FpmPaths.TestApplyFolder);
        }
    }
}
