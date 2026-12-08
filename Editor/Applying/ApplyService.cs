using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Detection;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.HPatch;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Core.Package;
using Syebun.FbxPatchManager.Core.Records;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Logging;
using Syebun.FbxPatchManager.Services;
using Syebun.FbxPatchManager.Targets;
using UnityEditor;

namespace Syebun.FbxPatchManager.Applying
{
    /// <summary>
    /// 適用トランザクション（内部設計書7.2）。
    /// 検証が通るまでプロジェクト内のファイルには触れず、置き換えに失敗したら元に戻す。
    /// </summary>
    public sealed class ApplyService
    {
        readonly PatchEngine _engine;
        readonly TargetHandlerRegistry _targets;
        readonly ApplyRecordStore _records;
        readonly HashCache _hashCache;

        public ApplyService(PatchEngine engine, TargetHandlerRegistry targets, ApplyRecordStore records, HashCache hashCache)
        {
            _engine = engine;
            _targets = targets;
            _records = records;
            _hashCache = hashCache;
        }

        public ApplyOutcome Apply(ApplyRequest request)
        {
            var stopwatch = Stopwatch.StartNew();
            var outcome = new ApplyOutcome { Mode = request.Mode };
            var target = request.Target;
            var handler = _targets.Get(target.Type);
            var sourcePath = request.Source.File.AssetPath;
            var tempDir = FpmPaths.CreateTempDirectory();

            FpmLog.Info($"apply start: {request.Manifest.Id} {request.Manifest.Version} target={target.Key} source={sourcePath} mode={request.Mode}");
            using (var progress = new EditorProgress(L.Tr("progress.title"), request.ShowProgress))
            {
                try
                {
                    // 1. 事前確認：適用直前にベースのハッシュを計算し直す（キャッシュは使わない）。
                    progress.Step(L.Tr("progress.verifyBase"));
                    var sourceSha = Sha256Hasher.ComputeFile(FpmPaths.ToFull(sourcePath), progress, progress.Token);
                    var patchBase = target.Bases.FirstOrDefault(b => Sha256Hasher.Equal(b.Sha256, sourceSha))
                                    ?? throw new FpmException(FpmErrorCode.E02BaseMismatch, sourcePath);
                    outcome.UsedBase = patchBase;

                    // 2. 展開：差分を取り出して検証し、一時ファイルへ適用する。
                    progress.Step(L.Tr("progress.extract"));
                    var diffTemp = Path.Combine(tempDir, "diff.bin");
                    var outputTemp = Path.Combine(tempDir, "output.bin");
                    using (var package = PatchPackage.Open(ResolvePath(request.PatchFilePath)))
                        package.ExtractDiff(patchBase, diffTemp);

                    progress.Step(L.Tr("progress.patch"));
                    _engine.ApplyFile(FpmPaths.ToFull(sourcePath), diffTemp, outputTemp, progress, progress.Token);

                    // 3. 検証：出力のハッシュが一致しなければ何も変えずに終える。
                    progress.Step(L.Tr("progress.verifyOutput"));
                    var outputSha = Sha256Hasher.ComputeFile(outputTemp, progress, progress.Token);
                    if (!Sha256Hasher.Equal(outputSha, target.Output.Sha256))
                        throw new FpmException(FpmErrorCode.E04OutputMismatch, $"{outputSha} != {target.Output.Sha256}");

                    // 4〜5. 置き換えとインポート。
                    progress.Step(L.Tr("progress.import"));
                    if (request.Mode == ApplyModes.Overwrite)
                        ApplyOverwrite(request, sourcePath, sourceSha, outputTemp, tempDir, outcome);
                    else
                        ApplySeparate(request, sourcePath, outputTemp, tempDir, outcome);

                    handler.AfterImport(outcome.OutputAssetPath, target, outcome);
                    outcome.OutputGuid = AssetDatabase.AssetPathToGUID(outcome.OutputAssetPath);

                    // 6. 記録。
                    var outputFile = new FileInfo(FpmPaths.ToFull(outcome.OutputAssetPath));
                    _hashCache.Set(outcome.OutputAssetPath, outputFile.Length, outputFile.LastWriteTimeUtc, outputSha);
                    _hashCache.Save();
                    _records.Upsert(new ApplyRecord
                    {
                        PatchId = request.Manifest.Id,
                        PatchVersion = request.Manifest.Version,
                        TargetKey = target.Key,
                        BaseLabel = patchBase.Label,
                        BaseSha256 = patchBase.Kind == BaseKinds.Original ? patchBase.Sha256 : FindOriginalSha(request, sourcePath, patchBase),
                        SourcePath = sourcePath,
                        Mode = request.Mode,
                        OutputPath = outcome.OutputAssetPath,
                        OutputGuid = outcome.OutputGuid,
                        BackupPath = outcome.BackupPath ?? FindPreviousBackup(request, outcome.OutputAssetPath),
                        // 上書きで前回マテリアルを差し替えたPrefabのバックアップは、元に戻せるよう引き継ぐ。
                        MaterialPrefabs = request.Mode == ApplyModes.Overwrite ? FindPreviousMaterialPrefabs(request, outcome.OutputAssetPath) : new List<PrefabBackup>(),
                        AppliedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz"),
                        ToolVersion = ToolInfo.Version,
                    });

                    outcome.Seconds = stopwatch.Elapsed.TotalSeconds;
                    FpmLog.Info($"apply done: {outcome.OutputAssetPath} ({outcome.Seconds:0.00}s)");
                    return outcome;
                }
                catch (OperationCanceledException)
                {
                    FpmLog.Warn("apply canceled");
                    throw;
                }
                catch (FpmException e)
                {
                    FpmLog.Error($"apply failed: {e.Message}");
                    throw;
                }
                finally
                {
                    TryDeleteDirectory(tempDir);
                }
            }
        }

        void ApplyOverwrite(ApplyRequest request, string sourcePath, string sourceSha, string outputTemp, string tempDir, ApplyOutcome outcome)
        {
            if (request.Backup)
                outcome.BackupPath = BackupStore.Backup(sourcePath, request.Manifest.Id, sourceSha);
            else
                outcome.Warn(FpmWarningCode.W04NoBackup, sourcePath);

            ReplaceContent(sourcePath, outputTemp, tempDir);
            outcome.OutputAssetPath = sourcePath;
            outcome.CreatedOrUpdated.Add(sourcePath);
        }

        void ApplySeparate(ApplyRequest request, string sourcePath, string outputTemp, string tempDir, ApplyOutcome outcome)
        {
            var folder = string.IsNullOrEmpty(request.OutputFolder) ? Path.GetDirectoryName(sourcePath)?.Replace('\\', '/') : request.OutputFolder.TrimEnd('/');
            var fileName = string.IsNullOrEmpty(request.OutputFileName) ? request.Target.Output.FileName : request.OutputFileName;
            if (!ManifestSerializer.IsSafeFileName(fileName))
                throw new FpmException(FpmErrorCode.E06FileAccess, "invalid output file name: " + fileName);
            if (!Path.GetExtension(fileName).Equals(Path.GetExtension(sourcePath), StringComparison.OrdinalIgnoreCase))
                fileName += Path.GetExtension(sourcePath);
            EnsureFolder(folder);
            var destination = folder + "/" + fileName;

            if (File.Exists(FpmPaths.ToFull(destination)))
            {
                var existingSha = Sha256Hasher.ComputeFile(FpmPaths.ToFull(destination));
                if (IsKnownOutput(request.Manifest, request.Target, existingSha))
                {
                    // 同じパッチの旧版（または同じ版）の出力：中身だけ置き換えてGUIDを保つ。
                    ReplaceContent(destination, outputTemp, tempDir);
                    outcome.OutputAssetPath = destination;
                    outcome.CreatedOrUpdated.Add(destination);
                    return;
                }
                var unique = AssetDatabase.GenerateUniqueAssetPath(destination);
                outcome.Warn(FpmWarningCode.W03OutputNameConflict, $"{destination} -> {unique}");
                destination = unique;
            }

            CreateNew(sourcePath, destination, outputTemp);
            outcome.OutputAssetPath = destination;
            outcome.CreatedOrUpdated.Add(destination);
        }

        static bool IsKnownOutput(PatchManifest manifest, PatchTarget target, string sha) =>
            Sha256Hasher.Equal(target.Output.Sha256, sha) ||
            (manifest.History?.Any(h => Sha256Hasher.Equal(h.OutputSha256, sha)) ?? false);

        /// <summary>既存アセットの中身だけを置き換える（.metaとGUIDはそのまま）。失敗したら元の中身に戻す。</summary>
        static void ReplaceContent(string assetPath, string newContent, string tempDir)
        {
            var full = FpmPaths.ToFull(assetPath);
            var rollback = Path.Combine(tempDir, "rollback.bin");
            File.Copy(full, rollback, true);
            AssetDatabase.DisallowAutoRefresh();
            try
            {
                try
                {
                    File.Copy(newContent, full, true);
                }
                catch (IOException e)
                {
                    File.Copy(rollback, full, true);
                    throw new FpmException(FpmErrorCode.E06FileAccess, e.Message, e);
                }
            }
            finally
            {
                AssetDatabase.AllowAutoRefresh();
            }
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        }

        /// <summary>新しいファイルとして置く。.metaを先に書き、インポート設定を引き継ぐ。失敗したら作ったものを消す。</summary>
        static void CreateNew(string sourcePath, string destination, string newContent)
        {
            var full = FpmPaths.ToFull(destination);
            string guid;
            AssetDatabase.DisallowAutoRefresh();
            try
            {
                guid = ImporterSettingsCloner.WriteClonedMeta(sourcePath, destination);
                File.Copy(newContent, full, false);
            }
            catch (IOException e)
            {
                if (File.Exists(full)) File.Delete(full);
                if (File.Exists(full + ".meta")) File.Delete(full + ".meta");
                throw new FpmException(FpmErrorCode.E06FileAccess, e.Message, e);
            }
            finally
            {
                AssetDatabase.AllowAutoRefresh();
            }

            AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceUpdate);
            if (guid == null) ImporterSettingsCloner.CopyImporterSettings(sourcePath, destination);
        }

        static void EnsureFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;
            if (!folder.StartsWith("Assets", StringComparison.Ordinal))
                throw new FpmException(FpmErrorCode.E06FileAccess, "output folder must be under Assets: " + folder);
            var parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        string FindOriginalSha(ApplyRequest request, string sourcePath, PatchBase usedBase)
        {
            // 旧版の出力から更新した場合は、最初に当てた元ファイルのハッシュを記録から引き継ぐ。
            var previous = _records.FindAll(request.Manifest.Id, request.Target.Key)
                .LastOrDefault(r => string.Equals(r.OutputPath, sourcePath, StringComparison.OrdinalIgnoreCase));
            return previous?.BaseSha256 ?? usedBase.Sha256;
        }

        List<PrefabBackup> FindPreviousMaterialPrefabs(ApplyRequest request, string outputPath)
        {
            var previous = _records.FindAll(request.Manifest.Id, request.Target.Key)
                .LastOrDefault(r => string.Equals(r.OutputPath, outputPath, StringComparison.OrdinalIgnoreCase));
            return previous?.MaterialPrefabs?.ToList() ?? new List<PrefabBackup>();
        }

        string FindPreviousBackup(ApplyRequest request, string outputPath)
        {
            var previous = _records.FindAll(request.Manifest.Id, request.Target.Key)
                .LastOrDefault(r => string.Equals(r.OutputPath, outputPath, StringComparison.OrdinalIgnoreCase));
            return previous?.BackupPath;
        }

        /// <summary>
        /// 元に戻す（内部設計書7.4）。上書きはバックアップから中身を戻し、別ファイルは出力を削除する。
        /// 削除の確認は呼び出し側（画面）で行う。
        /// </summary>
        /// <returns>
        /// 戻さなかったPrefab（上書きでマテリアルを差し替えた後に、利用者が変えていたもの）。
        /// </returns>
        public List<string> Revert(ApplyRecord record)
        {
            var skipped = new List<string>();
            if (record.Mode == ApplyModes.Overwrite)
            {
                if (string.IsNullOrEmpty(record.BackupPath))
                    throw new FpmException(FpmErrorCode.E06FileAccess, "no backup for " + record.OutputPath);
                // マテリアルを差し替えたPrefabを先に戻し、FBXは最後に戻す。
                skipped.AddRange(Prefabs.OverwriteMaterialService.Restore(record.MaterialPrefabs));
                BackupStore.Restore(record.BackupPath, record.OutputPath, record.BaseSha256);
                AssetDatabase.ImportAsset(record.OutputPath, ImportAssetOptions.ForceUpdate);
            }
            else
            {
                // 生成したPrefabを先に（後から作ったものから）消し、出力FBXは最後に消す。
                // 先にFBXを消すと、それを元にしたPrefabが読み込み直されて「Prefabの読み込みに問題」のエラーが出るため。
                var paths = record.GeneratedPrefabPaths.AsEnumerable().Reverse().Concat(new[] { record.OutputPath })
                    .Where(p => AssetDatabase.LoadMainAssetAtPath(p) != null)
                    .ToArray();
                var failed = new List<string>();
                if (paths.Length > 0) AssetDatabase.DeleteAssets(paths, failed);
                if (failed.Count > 0) FpmLog.Warn("revert: could not delete " + string.Join(", ", failed));
            }
            _records.Remove(record);
            FpmLog.Info($"reverted: {record.PatchId} {record.OutputPath}");
            return skipped;
        }

        static string ResolvePath(string path) => Path.IsPathRooted(path) ? path : FpmPaths.ToFull(path);

        static void TryDeleteDirectory(string dir)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch (IOException)
            {
                // Temp配下なのでUnity終了時に消える。
            }
        }
    }
}
