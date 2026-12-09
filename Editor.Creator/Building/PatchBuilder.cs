using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.HPatch;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Core.Package;
using Syebun.FbxPatchManager.Creator.DiffCreation;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Logging;
using Syebun.FbxPatchManager.Services;
using UnityEditor;

namespace Syebun.FbxPatchManager.Creator.Building
{
    /// <summary>
    /// 配布者ビルド（外部仕様書7.4・内部設計書9.2）。全ベース分の差分を作り、利用者と同じC#実装で試し当てしてから
    /// .fbxpatchに入れる。こうすると、配布する差分は必ず利用者側で当たる。
    /// </summary>
    public sealed class PatchBuilder
    {
        readonly IDiffCreator _creator;
        readonly PatchEngine _engine;

        public PatchBuilder(IDiffCreator creator, PatchEngine engine)
        {
            _creator = creator;
            _engine = engine;
        }

        public static PatchBuilder CreateDefault() =>
            new PatchBuilder(FpmServices.Discover<IDiffCreator>().FirstOrDefault(c => c.IsAvailable(out _)) ??
                             FpmServices.Discover<IDiffCreator>().FirstOrDefault(), FpmServices.Engine);

        sealed class EffectiveBase
        {
            public string Label;
            public string Kind;
            public string FullPath;
            public long Size;
            public string Sha256;
            public BaseInfo Info;
        }

        public BuildResult Build(PatchProject project, IBuildInteraction ui)
        {
            var stopwatch = Stopwatch.StartNew();
            var version = project.BuildTarget()
                          ?? throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.noVersion"));
            var result = new BuildResult { Version = version.version };
            var temp = FpmPaths.CreateTempDirectory();
            FpmLog.Info($"build start: {project.Id} {version.version}");
            try
            {
                // 1. 入力の検証
                Step(ui, L.Tr("build.progress.validate"), 0f);
                var modified = CreatorPaths.Resolve(version.modifiedPath);
                ValidateBasics(project, version, modified);
                var modifiedSha = Sha256Hasher.ComputeFile(modified);
                var modifiedSize = new FileInfo(modified).Length;
                var history = ValidateVersions(project, version, modifiedSha, result, ui);
                result.OutputSha256 = modifiedSha;
                result.OutputSize = modifiedSize;

                // 2. ベースの確定（元FBXの各版＋それより古い版の改変FBX）
                var bases = CollectBases(project, history, modifiedSha);
                if (bases.Count == 0) throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.noBase"));
                var options = ParseOptions(project.hdiffOptions);

                // 3〜5. 差分の作成・試し当て・サイズ確認
                var manifestBases = new List<PatchBase>();
                var files = new Dictionary<string, string>();
                for (var i = 0; i < bases.Count; i++)
                {
                    var b = bases[i];
                    Step(ui, L.Tr("build.progress.diff", b.Label), 0.1f + 0.7f * i / bases.Count);
                    var diffFile = Path.Combine(temp, $"{i}.hdiff");
                    var imported = TryUseImported(b, diffFile, modifiedSha, temp);
                    if (!imported)
                    {
                        if (_creator == null || !_creator.IsAvailable(out var reason))
                            throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.noCreator", b.Label, _creator == null ? "-" : WhyUnavailable(_creator)));
                        _creator.Create(b.FullPath, modified, diffFile, options, CancellationToken.None);
                        Step(ui, L.Tr("build.progress.verify", b.Label), 0.1f + 0.7f * (i + 0.5f) / bases.Count);
                        Verify(b, diffFile, modifiedSha, temp);
                    }

                    var diffSize = new FileInfo(diffFile).Length;
                    var ratio = modifiedSize > 0 ? (double)diffSize / modifiedSize : 0;
                    result.Diffs.Add(new BuiltDiff { Label = b.Label, Kind = b.Kind, Size = diffSize, Ratio = ratio, Imported = imported });
                    if (ratio > project.sizeWarningRatio)
                    {
                        var detail = L.Tr("build.largeDiff", b.Label, (ratio * 100).ToString("0"), (project.sizeWarningRatio * 100).ToString("0"));
                        result.Warn(FpmWarningCode.B03DiffTooLarge, detail);
                        if (!ui.ConfirmWarning(FpmWarningCode.B03DiffTooLarge, detail)) throw new OperationCanceledException();
                    }

                    var entry = $"diffs/{i:00}_{CreatorPaths.Ascii(b.Label)}.hdiff";
                    files[entry] = diffFile;
                    manifestBases.Add(new PatchBase
                    {
                        Label = b.Label,
                        Kind = b.Kind,
                        Size = b.Size,
                        Sha256 = b.Sha256,
                        Diff = new DiffEntry { Path = entry, Size = diffSize, Sha256 = Sha256Hasher.ComputeFile(diffFile) },
                        Hints = b.Kind == BaseKinds.Original ? Hints(b.Info) : null,
                    });
                }

                // 6. マニフェスト
                Step(ui, L.Tr("build.progress.package"), 0.85f);
                var manifest = BuildManifest(project, version, modified, modifiedSize, modifiedSha, manifestBases, history);
                if (project.readme != null)
                {
                    var readmePath = Path.Combine(temp, "README.md");
                    File.WriteAllText(readmePath, project.readme.text);
                    files["README.md"] = readmePath;
                }

                // 7. 書き出し（一時ファイルに書いてから移す）
                var folder = OutputFolder(project);
                Directory.CreateDirectory(folder);
                var package = Path.Combine(folder, $"{FpmPaths.Sanitize(project.Id)}_{FpmPaths.Sanitize(version.version)}{PatchPackage.Extension}");
                var assetPath = FpmPaths.ToProjectRelative(package);
                var insideAssets = assetPath.StartsWith("Assets/", StringComparison.Ordinal);
                // 配布者自身のプロジェクトでは、取り込み時に適用ウィザードを開かない。
                if (insideAssets) Importing.PatchImportWatcher.Suppress(assetPath);
                PatchPackageWriter.Write(package, manifest, files);
                if (insideAssets) AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                result.PackagePath = package;

                // 8. 記録
                Step(ui, L.Tr("build.progress.record"), 0.95f);
                Record(version, result);
                project.lastBuildPath = CreatorPaths.ToStored(package);
                EditorUtility.SetDirty(project);
                AssetDatabase.SaveAssetIfDirty(project);

                result.Seconds = stopwatch.Elapsed.TotalSeconds;
                FpmLog.Info($"build done: {FpmPaths.ToProjectRelative(package)} ({result.Seconds:0.0}s, {result.Diffs.Count} diffs)");
                return result;
            }
            catch (FpmException e)
            {
                FpmLog.Error("build failed: " + e.Message);
                throw;
            }
            finally
            {
                try
                {
                    Directory.Delete(temp, true);
                }
                catch (IOException)
                {
                }
            }
        }

        /// <summary>
        /// ビルドの出力先（絶対パス）。buildFolderが空ならパッチプロジェクトと同じフォルダ、
        /// パッチプロジェクトがアセットとして保存されていなければ FBXPatchBuilds/。
        /// </summary>
        public static string OutputFolder(PatchProject project)
        {
            if (!string.IsNullOrWhiteSpace(project.buildFolder)) return CreatorPaths.Resolve(project.buildFolder);
            var assetPath = AssetDatabase.GetAssetPath(project);
            var folder = string.IsNullOrEmpty(assetPath) ? "FBXPatchBuilds" : Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            return CreatorPaths.Resolve(folder);
        }

        static void Step(IBuildInteraction ui, string message, float progress)
        {
            if (ui.Progress(message, progress)) throw new OperationCanceledException();
        }

        static string WhyUnavailable(IDiffCreator creator)
        {
            creator.IsAvailable(out var reason);
            return reason;
        }

        static void ValidateBasics(PatchProject p, VersionInfo v, string modified)
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(p.displayName)) errors.Add("displayName");
            if (!PatchVersions.IsValidLabel(v.version)) errors.Add(L.Tr("build.invalidVersionLabel", v.version ?? "", PatchVersions.MaxLabelLength));
            if (modified == null || !File.Exists(modified)) errors.Add(L.Tr("build.missingModified", $"{PatchVersions.Display(v.version)}: {v.modifiedPath}"));
            if (p.target.type != TargetTypes.Fbx && p.target.type != TargetTypes.Texture) errors.Add("target.type");
            if (!string.IsNullOrWhiteSpace(p.readmeUrl) && !WebLink.IsSafe(p.readmeUrl)) errors.Add(L.Tr("build.invalidReadmeUrl", p.readmeUrl.Trim()));
            for (var i = 0; i < p.target.materialMap.Count; i++)
            {
                var m = p.target.materialMap[i];
                if (m == null) continue;
                if (m.material == null || !AssetDatabase.Contains(m.material)) errors.Add(L.Tr("build.materialMissing", i + 1));
                if (string.IsNullOrWhiteSpace(m.rendererPath) && string.IsNullOrWhiteSpace(m.sourceMaterial)) errors.Add(L.Tr("build.materialNoTarget", i + 1));
                if (m.slot >= 0 && string.IsNullOrWhiteSpace(m.rendererPath)) errors.Add(L.Tr("build.materialSlotNeedsRenderer", i + 1));
            }
            if (errors.Count > 0) throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.invalidInput", string.Join(", ", errors)));
        }

        /// <summary>古い版の、履歴と旧版ベースに使う情報。</summary>
        sealed class OlderVersion
        {
            public VersionInfo Info;
            public string FullPath;
            public long Size;
            public string Sha256;
        }

        /// <summary>
        /// 版の一覧を検査する。版番号の重複と、古い版と同じ中身は入力の誤りとして止める（B01）。
        /// 以前同じ版番号でビルドしたときと改変FBXの中身が違う場合はB02の警告とし、配布者に続行するかを確かめる。
        /// 古い版の改変FBXのハッシュを集めて返す（ファイルが無ければ、ビルド時の記録を使う）。
        /// </summary>
        static List<OlderVersion> ValidateVersions(PatchProject p, VersionInfo target, string modifiedSha, BuildResult result, IBuildInteraction ui)
        {
            var duplicated = p.versions.Where(v => v != null).GroupBy(v => (v.version ?? "").Trim()).FirstOrDefault(g => g.Count() > 1);
            if (duplicated != null)
                throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.invalidInput", L.Tr("build.duplicateVersion", PatchVersions.Display(duplicated.Key))));
            if (target.IsBuilt && !Sha256Hasher.Equal(target.builtOutputSha256, modifiedSha))
                ConfirmChanged(target, result, ui);

            var older = new List<OlderVersion>();
            foreach (var v in p.OlderThan(target))
            {
                var full = CreatorPaths.Resolve(v.modifiedPath);
                var o = new OlderVersion { Info = v };
                if (full != null && File.Exists(full))
                {
                    o.FullPath = full;
                    o.Size = new FileInfo(full).Length;
                    o.Sha256 = Sha256Hasher.ComputeFile(full);
                    if (v.IsBuilt && !Sha256Hasher.Equal(v.builtOutputSha256, o.Sha256))
                        ConfirmChanged(v, result, ui);
                }
                else if (v.IsBuilt)
                {
                    o.Size = v.builtOutputSize;
                    o.Sha256 = v.builtOutputSha256;
                    result.Notes.Add(L.Tr("build.previousMissing", PatchVersions.Display(v.version)));
                }
                else
                {
                    result.Notes.Add(L.Tr("build.previousSkipped", PatchVersions.Display(v.version)));
                    continue;
                }
                if (Sha256Hasher.Equal(o.Sha256, modifiedSha))
                    throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.invalidInput", L.Tr("build.sameOutput", PatchVersions.Display(v.version), PatchVersions.Display(target.version))));
                older.Add(o);
            }
            return older;
        }

        /// <summary>B02：ビルド済みの版の改変FBXが、そのときと違う。続行しなければ中止する。</summary>
        static void ConfirmChanged(VersionInfo v, BuildResult result, IBuildInteraction ui)
        {
            var detail = L.Tr("build.sameVersionDifferent", PatchVersions.Display(v.version));
            result.Warn(FpmWarningCode.B02VersionContentChanged, detail);
            FpmLog.Warn("B02: " + detail);
            if (!ui.ConfirmWarning(FpmWarningCode.B02VersionContentChanged, detail)) throw new OperationCanceledException();
        }

        List<EffectiveBase> CollectBases(PatchProject p, List<OlderVersion> older, string modifiedSha)
        {
            var list = new List<EffectiveBase>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { modifiedSha };
            foreach (var info in p.bases)
            {
                var full = CreatorPaths.Resolve(info.path);
                if (full == null || !File.Exists(full))
                    throw new FpmException(FpmErrorCode.E01BaseNotFound, $"{info.label}: {info.path}");
                var sha = Sha256Hasher.ComputeFile(full);
                if (!string.IsNullOrEmpty(info.sha256) && !Sha256Hasher.Equal(info.sha256, sha))
                    throw new FpmException(FpmErrorCode.E02BaseMismatch, L.Tr("build.baseChanged", info.label));
                info.sha256 = sha;
                info.size = new FileInfo(full).Length;
                if (!seen.Add(sha)) continue;
                list.Add(new EffectiveBase { Label = info.label, Kind = BaseKinds.Original, FullPath = full, Size = info.size, Sha256 = sha, Info = info });
            }

            if (!p.includePreviousOutputs) return list;
            foreach (var o in older.Where(o => o.FullPath != null))
            {
                if (!seen.Add(o.Sha256)) continue;
                list.Add(new EffectiveBase
                {
                    Label = PatchVersions.Display(o.Info.version),
                    Kind = BaseKinds.PreviousOutput,
                    FullPath = o.FullPath,
                    Size = o.Size,
                    Sha256 = o.Sha256,
                });
            }
            return list;
        }

        /// <summary>-SDのない指定や、zstdと無圧縮以外の圧縮は、適用側が扱えないため止める。</summary>
        public static List<string> ParseOptions(string text)
        {
            var options = Regex.Split(text ?? "", @"\s+").Where(s => s.Length > 0).ToList();
            if (!options.Any(o => o.StartsWith("-SD", StringComparison.Ordinal)))
                throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.optionsNeedSD"));
            foreach (var c in options.Where(o => o.StartsWith("-c-", StringComparison.Ordinal)))
                if (!c.StartsWith("-c-zstd", StringComparison.Ordinal))
                    throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.optionsCompression", c));
            return options;
        }

        bool TryUseImported(EffectiveBase b, string diffFile, string modifiedSha, string temp)
        {
            var info = b.Info;
            if (info == null || string.IsNullOrEmpty(info.importedDiffPath)) return false;
            var path = CreatorPaths.Resolve(info.importedDiffPath);
            if (path == null || !File.Exists(path) || !Sha256Hasher.Equal(Sha256Hasher.ComputeFile(path), info.importedDiffSha256)) return false;
            File.Copy(path, diffFile, true);
            try
            {
                Verify(b, diffFile, modifiedSha, temp);
                return true;
            }
            catch (FpmException e)
            {
                // 改変ファイルが取り込み時から変わった場合など。新しく作り直す。
                FpmLog.Warn($"imported diff for {b.Label} no longer matches, recreating: {e.Detail}");
                return false;
            }
        }

        /// <summary>試し当て：利用者と同じC#実装で当て、出力が改変ファイルと一致することを確かめる（B01）。</summary>
        void Verify(EffectiveBase b, string diffFile, string modifiedSha, string temp)
        {
            var output = Path.Combine(temp, "verify.bin");
            try
            {
                _engine.ApplyFile(b.FullPath, diffFile, output);
            }
            catch (FpmException e)
            {
                throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, $"{b.Label}: {e.ShortCode} {e.Detail}", e);
            }
            var sha = Sha256Hasher.ComputeFile(output);
            File.Delete(output);
            if (!Sha256Hasher.Equal(sha, modifiedSha))
                throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.verifyMismatch", b.Label));
        }

        static BaseHints Hints(BaseInfo info)
        {
            if (info == null) return null;
            var path = !string.IsNullOrEmpty(info.hintPath) ? info.hintPath : CreatorPaths.IsAssetPath(info.path) ? info.path : null;
            var name = !string.IsNullOrEmpty(info.hintFileName) ? info.hintFileName : Path.GetFileName(info.path);
            return new BaseHints { Path = path, FileName = name };
        }

        /// <summary>マテリアルの指定をマニフェストの形にする。マテリアルはGUID・パス・名前で持つ。</summary>
        static List<MaterialAssignment> MaterialMap(List<MaterialSlotInfo> slots)
        {
            var result = new List<MaterialAssignment>();
            foreach (var m in slots)
            {
                if (m == null) continue;
                var path = m.material != null ? AssetDatabase.GetAssetPath(m.material) : null;
                result.Add(new MaterialAssignment
                {
                    RendererPath = string.IsNullOrWhiteSpace(m.rendererPath) ? null : m.rendererPath.Trim().Replace('\\', '/').Trim('/'),
                    Slot = m.slot >= 0 ? m.slot : (int?)null,
                    SourceMaterial = string.IsNullOrWhiteSpace(m.sourceMaterial) ? null : m.sourceMaterial.Trim(),
                    Material = new MaterialReference
                    {
                        Guid = string.IsNullOrEmpty(path) ? null : AssetDatabase.AssetPathToGUID(path),
                        Path = string.IsNullOrEmpty(path) ? null : path,
                        Name = m.material != null ? m.material.name : null,
                    },
                });
            }
            return result;
        }

        static PatchManifest BuildManifest(PatchProject p, VersionInfo v, string modified, long size, string sha, List<PatchBase> bases, List<OlderVersion> older)
        {
            var target = new PatchTarget
            {
                Key = string.IsNullOrWhiteSpace(p.target.key) ? "main" : p.target.key,
                Type = p.target.type,
                Output = new OutputInfo
                {
                    FileName = string.IsNullOrWhiteSpace(p.target.outputFileName) ? Path.GetFileName(modified) : p.target.outputFileName,
                    Size = size,
                    Sha256 = sha,
                },
                Bases = bases,
            };
            if (!string.IsNullOrWhiteSpace(p.target.importOverridesJson))
            {
                try
                {
                    target.ImportOverrides = JObject.Parse(p.target.importOverridesJson);
                }
                catch (Newtonsoft.Json.JsonException e)
                {
                    throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, "importOverrides: " + e.Message);
                }
            }
            var t = p.target;
            if (p.target.type == TargetTypes.Fbx && (t.sourcePrefabPaths.Count > 0 || t.renameMap.Count > 0 || t.materialMap.Count > 0 || t.nameRule != PrefabNameRuleDefault))
            {
                target.Prefab = new PrefabRule
                {
                    SourcePrefabPaths = t.sourcePrefabPaths.Where(s => !string.IsNullOrWhiteSpace(s)).ToList(),
                    NameRule = string.IsNullOrWhiteSpace(t.nameRule) ? null : t.nameRule,
                    RenameMap = t.renameMap.Where(r => !string.IsNullOrWhiteSpace(r.from)).Select(r => new RenameEntry { From = r.from, To = r.to }).ToList(),
                    MaterialMap = MaterialMap(t.materialMap),
                };
            }

            return new PatchManifest
            {
                Id = p.Id,
                DisplayName = p.displayName.Trim(),
                Version = v.version.Trim(),
                VersionOrder = p.OrderOf(v),
                Author = string.IsNullOrWhiteSpace(p.author) ? null : p.author,
                Url = string.IsNullOrWhiteSpace(p.url) ? null : p.url,
                ReadmeUrl = WebLink.Normalize(p.readmeUrl),
                MinToolVersion = string.IsNullOrWhiteSpace(p.minToolVersion) ? ToolInfo.Version : p.minToolVersion,
                ReleaseNotes = string.IsNullOrWhiteSpace(v.notes) ? null : v.notes,
                RequiredProducts = p.requiredProducts.Where(r => !string.IsNullOrWhiteSpace(r.name)).Select(r => new RequiredProduct
                {
                    Name = r.name,
                    Versions = (r.versions ?? "").Split(',').Select(v => v.Trim()).Where(v => v.Length > 0).ToList(),
                    Url = string.IsNullOrWhiteSpace(r.url) ? null : r.url,
                }).ToList(),
                DefaultMode = string.IsNullOrWhiteSpace(p.defaultMode) ? null : p.defaultMode,
                DefaultOutputFolder = string.IsNullOrWhiteSpace(p.defaultOutputFolder) ? null : p.defaultOutputFolder,
                Targets = new List<PatchTarget> { target },
                History = older
                    .Select(o => new HistoryEntry { Version = o.Info.version, OutputSize = o.Size, OutputSha256 = o.Sha256 })
                    .ToList(),
            };
        }

        const string PrefabNameRuleDefault = "{SourcePrefab}_{PatchName}";

        static void Record(VersionInfo v, BuildResult result)
        {
            v.builtDate = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz");
            v.builtOutputSize = result.OutputSize;
            v.builtOutputSha256 = result.OutputSha256;
            v.builtDiffs = result.Diffs.Select(d => new DiffSizeInfo { label = d.Label, size = d.Size }).ToList();
        }
    }
}
