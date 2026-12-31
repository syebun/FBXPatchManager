using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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
    /// パッチ（FBXは.fbxpatch、テクスチャは.texpatch）に入れる。こうすると、配布する差分は必ず利用者側で当たる。
    /// 差分の作り方はDiffSetBuilder、古い版の出力の用意はOlderOutputsにある。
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

        public BuildResult Build(PatchProject project, IBuildInteraction ui)
        {
            var stopwatch = Stopwatch.StartNew();
            var version = project.BuildTarget()
                          ?? throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.noVersion"));
            FpmLog.Info($"build start: {project.Id} {version.version}");
            using (var c = new BuildContext(project, version, ui))
            {
                try
                {
                    Build(c);
                }
                catch (FpmException e)
                {
                    FpmLog.Error("build failed: " + e.Message);
                    throw;
                }
                c.Result.Seconds = stopwatch.Elapsed.TotalSeconds;
                FpmLog.Info($"build done: {FpmPaths.ToProjectRelative(c.Result.PackagePath)} ({c.Result.Seconds:0.0}s, {c.Result.Diffs.Count} diffs)");
                return c.Result;
            }
        }

        void Build(BuildContext c)
        {
            // 1. 入力の検証
            c.Step(L.Tr("build.progress.validate"), 0f);
            c.Modified = CreatorPaths.Resolve(c.Version.modifiedPath);
            Validate(c.Project, c.Version, c.Modified);
            c.Options = ParseOptions(c.Project.hdiffOptions);
            c.SourceSha256 = Sha256Hasher.ComputeFile(c.Modified);
            var sourceChanged = c.Version.IsBuilt && !Sha256Hasher.Equal(BuildContext.SourceShaAtBuild(c.Version), c.SourceSha256);
            if (sourceChanged) c.Confirm(FpmWarningCode.B02VersionContentChanged, L.Tr("build.sameVersionDifferent", c.VersionLabel));

            // 2. ベースの確定（元FBXの各版＋それより古い版の出力）
            c.Older = OlderOutputs.Collect(c);
            c.Bases = CollectBases(c);
            if (c.Bases.Count == 0) throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.noBase"));

            // 3〜4. 差分の作成と試し当て
            var set = new DiffSetBuilder(c, _creator, _engine).Create();
            c.Result.OutputSha256 = set.OutputSha256;
            c.Result.OutputSize = set.OutputSize;
            c.Result.Notes.AddRange(set.Notes);
            // 改変ファイルは前と同じでも、差分の方式や「±1の差を無視する」の設定が変わると出力ファイルは変わる。
            if (c.Version.IsBuilt && !sourceChanged && !Sha256Hasher.Equal(c.Version.builtOutputSha256, set.OutputSha256))
                c.Confirm(FpmWarningCode.B02VersionContentChanged, L.Tr("build.outputChanged", c.VersionLabel));

            // 5. サイズの確認
            foreach (var d in set.Diffs) CheckSize(c, set, d);

            // 6. マニフェスト
            c.Step(L.Tr("build.progress.package"), 0.9f);
            var files = new Dictionary<string, string>();
            var manifest = BuildManifest(c, set, files);
            if (c.Project.readme != null)
            {
                files["README.md"] = Path.Combine(c.Temp, "README.md");
                File.WriteAllText(files["README.md"], c.Project.readme.text);
            }

            // 7. 書き出し（一時ファイルに書いてから移す）
            c.Result.PackagePath = WritePackage(c, manifest, files);

            // 8. 記録
            c.Step(L.Tr("build.progress.record"), 0.95f);
            Record(c, set);
        }

        static void CheckSize(BuildContext c, DiffSet set, DiffFile d)
        {
            var ratio = set.OutputSize > 0 ? (double)d.Size / set.OutputSize : 0;
            c.Result.Diffs.Add(new BuiltDiff { Label = d.Base.Label, Kind = d.Base.Kind, Size = d.Size, Ratio = ratio, Imported = d.Imported, Image = d.Image });
            var limit = c.Project.sizeWarningRatio;
            if (ratio > limit)
                c.Confirm(FpmWarningCode.B03DiffTooLarge, L.Tr("build.largeDiff", d.Base.Label, (ratio * 100).ToString("0"), (limit * 100).ToString("0")));
        }

        static string WritePackage(BuildContext c, PatchManifest manifest, Dictionary<string, string> files)
        {
            var folder = OutputFolder(c.Project);
            Directory.CreateDirectory(folder);
            var name = Path.Combine(folder, $"{FpmPaths.Sanitize(c.Project.Id)}_{FpmPaths.Sanitize(c.Version.version)}");
            var package = name + PatchPackage.ExtensionFor(c.Project.target.type);
            // テクスチャも.fbxpatchで出していた頃のファイルが残っていると、配布で取り違えやすいので知らせる。
            var old = name + PatchPackage.FbxExtension;
            if (package != old && File.Exists(old)) c.Result.Notes.Add(L.Tr("build.oldExtension", Path.GetFileName(old), Path.GetFileName(package)));
            var assetPath = FpmPaths.ToProjectRelative(package);
            var insideAssets = assetPath.StartsWith("Assets/", StringComparison.Ordinal);
            // 配布者自身のプロジェクトでは、取り込み時に適用ウィザードを開かない。
            if (insideAssets) Importing.PatchImportWatcher.Suppress(assetPath);
            PatchPackageWriter.Write(package, manifest, files);
            if (insideAssets) AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            return package;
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

        static void Validate(PatchProject p, VersionInfo v, string modified)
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
            var duplicated = p.versions.Where(x => x != null).GroupBy(x => (x.version ?? "").Trim()).FirstOrDefault(g => g.Count() > 1);
            if (duplicated != null) errors.Add(L.Tr("build.duplicateVersion", PatchVersions.Display(duplicated.Key)));
            if (errors.Count > 0) throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, L.Tr("build.invalidInput", string.Join(", ", errors)));
        }

        /// <summary>差分の元にするファイルを集める。中身が同じものと、改変ファイルと同じ元ファイルは除く。</summary>
        static List<BuildBase> CollectBases(BuildContext c)
        {
            var p = c.Project;
            var list = new List<BuildBase>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { c.SourceSha256 };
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
                list.Add(new BuildBase { Label = info.label, Kind = BaseKinds.Original, FullPath = full, Size = info.size, Sha256 = sha, Info = info });
            }

            if (!p.includePreviousOutputs) return list;
            // 改変ファイルが古い版と同じでも、画像専用の差分では出力が変わりうるため、ここでは除かない（同じ出力になる場合はB01で止める）。
            seen.Remove(c.SourceSha256);
            foreach (var o in c.Older.Where(o => o.FullPath != null))
            {
                if (!seen.Add(o.Sha256)) continue;
                list.Add(new BuildBase
                {
                    Label = PatchVersions.Display(o.Version.version),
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

        static PatchBase BuildBaseEntry(DiffFile d, string entry) => new PatchBase
        {
            Label = d.Base.Label,
            Kind = d.Base.Kind,
            Size = d.Base.Size,
            Sha256 = d.Base.Sha256,
            Diff = new DiffEntry { Path = entry, Size = d.Size, Sha256 = Sha256Hasher.ComputeFile(d.FullPath) },
            Hints = d.Base.Kind == BaseKinds.Original ? Hints(d.Base.Info) : null,
        };

        /// <param name="files">パッケージに入れる差分を足す（パッケージ内のパス → ファイル）。</param>
        static PatchManifest BuildManifest(BuildContext c, DiffSet set, Dictionary<string, string> files)
        {
            var p = c.Project;
            var v = c.Version;
            var bases = new List<PatchBase>();
            foreach (var d in set.Diffs)
            {
                var entry = $"diffs/{bases.Count:00}_{CreatorPaths.Ascii(d.Base.Label)}{(d.Image ? ".imgdiff" : ".hdiff")}";
                files[entry] = d.FullPath;
                bases.Add(BuildBaseEntry(d, entry));
            }
            var target = new PatchTarget
            {
                Key = string.IsNullOrWhiteSpace(p.target.key) ? "main" : p.target.key,
                Type = p.target.type,
                Output = new OutputInfo
                {
                    FileName = string.IsNullOrWhiteSpace(p.target.outputFileName) ? Path.GetFileName(c.Modified) : p.target.outputFileName,
                    Size = set.OutputSize,
                    Sha256 = set.OutputSha256,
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
                MinToolVersion = RequiredToolVersion(p, set.Diffs.Any(d => d.Image)),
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
                History = c.Older
                    .Select(o => new HistoryEntry { Version = o.Version.version, OutputSize = o.Size, OutputSha256 = o.Sha256 })
                    .ToList(),
            };
        }

        /// <summary>
        /// 適用に要るツールの版。画像専用の差分は古いツールでは読めないので、「新しい版が必要」（E05）と伝わるように引き上げる。
        /// </summary>
        static string RequiredToolVersion(PatchProject p, bool image)
        {
            var required = string.IsNullOrWhiteSpace(p.minToolVersion) ? ToolInfo.Version : p.minToolVersion;
            if (!image || !SemVer.TryParse(required, out var set) || !SemVer.TryParse(ToolInfo.ImageDiffVersion, out var first)) return required;
            // 公開前の版（package.jsonをまだ上げていない）では、いまの版までにする。自分自身で読めなくなるため。
            if (ToolInfo.IsVersionKnown && SemVer.TryParse(ToolInfo.Version, out var current) && current.CompareTo(first) < 0) first = current;
            return set.CompareTo(first) >= 0 ? required : first.ToString();
        }

        const string PrefabNameRuleDefault = "{SourcePrefab}_{PatchName}";

        /// <summary>ビルドした内容を、パッチプロジェクトの版に記録する。</summary>
        static void Record(BuildContext c, DiffSet set)
        {
            var v = c.Version;
            v.builtDate = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz");
            v.builtOutputSize = set.OutputSize;
            v.builtOutputSha256 = set.OutputSha256;
            v.builtSourceSha256 = c.SourceSha256;
            v.builtImage = set.Recipe;
            v.builtDiffs = c.Result.Diffs.Select(d => new DiffSizeInfo { label = d.Label, size = d.Size }).ToList();
            c.Project.lastBuildPath = CreatorPaths.ToStored(c.Result.PackagePath);
            EditorUtility.SetDirty(c.Project);
            AssetDatabase.SaveAssetIfDirty(c.Project);
        }
    }
}
