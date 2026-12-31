using System;
using System.IO;
using System.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Creator.Building;
using Syebun.FbxPatchManager.Creator.DiffCreation;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Services;
using Syebun.FbxPatchManager.UI;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Syebun.FbxPatchManager.Creator.UI
{
    /// <summary>パッチプロジェクトの画面（外部仕様書10章）。基本情報・ターゲットとベース・Prefab生成ルール・ビルド・履歴を並べる。</summary>
    [CustomEditor(typeof(PatchProject))]
    public sealed class PatchProjectEditor : UnityEditor.Editor
    {
        // 差分作成の準備ができているか（hdiffz.dllを探すなど重い）。再描画ごとには調べず、
        // プロジェクトが変わったときと、設定画面から戻ったとき（数秒おき）に調べ直す。
        static (bool ready, string label, string detail)? _creatorStatus;
        static double _creatorCheckedAt;

        [InitializeOnLoadMethod]
        static void InitCreatorStatus() => EditorApplication.projectChanged += () => _creatorStatus = null;

        static (bool ready, string label, string detail) CreatorStatus()
        {
            if (_creatorStatus.HasValue && EditorApplication.timeSinceStartup - _creatorCheckedAt < 5) return _creatorStatus.Value;
            var creators = FpmServices.Discover<IDiffCreator>().ToList();
            var creator = creators.FirstOrDefault(c => c.IsAvailable(out _)) ?? creators.FirstOrDefault();
            _creatorStatus = creator != null && creator.IsAvailable(out var where)
                ? (true, L.Tr("creator.creatorReady", creator.Name), where)
                : (false, L.Tr("creator.creatorMissing") + (creator != null ? "\n" + WhyNot(creator) : ""), L.Tr("creator.creatorMissing") + (creator != null ? "\n" + WhyNot(creator) : ""));
            _creatorCheckedAt = EditorApplication.timeSinceStartup;
            return _creatorStatus.Value;
        }

        static readonly string[] Modes = { ApplyModes.Overwrite, ApplyModes.Separate };
        static readonly string[] Types = { TargetTypes.Fbx, TargetTypes.Texture };

        bool _showBasic = true, _showTarget = true, _showBases = true, _showVersions = true, _showPrefab, _showBuild = true;

        PatchProject Project => (PatchProject)target;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var p = Project;

            EditorGUILayout.LabelField(string.IsNullOrEmpty(p.displayName) ? p.name : p.displayName, FpmGui.WrappedBold);
            EditorGUILayout.HelpBox(L.Tr("creator.notDistributed"), MessageType.None);

            _showBasic = FpmGui.Section(_showBasic, L.Tr("creator.section.basic"));
            if (_showBasic) DrawBasic();

            _showTarget = FpmGui.Section(_showTarget, L.Tr("creator.section.target"));
            if (_showTarget) DrawTarget(p);

            _showBases = FpmGui.Section(_showBases, L.Tr("creator.section.bases"));
            if (_showBases) DrawBases(p);

            _showVersions = FpmGui.Section(_showVersions, L.Tr("creator.section.versions", p.versions.Count));
            if (_showVersions) DrawVersions(p);

            if (p.target.type == TargetTypes.Fbx)
            {
                _showPrefab = FpmGui.Section(_showPrefab, L.Tr("creator.section.prefab"));
                if (_showPrefab) DrawPrefabRule(p);
                }

            _showBuild = FpmGui.Section(_showBuild, L.Tr("creator.section.build"));
            if (_showBuild) DrawBuild(p);

            serializedObject.ApplyModifiedProperties();
        }

        void Field(string name, string labelKey)
        {
            var property = serializedObject.FindProperty(name);
            // チェックボックスは、長いラベルが見切れないよう左にチェック・右に折り返す文字で描く。
            if (property.propertyType == SerializedPropertyType.Boolean) FpmGui.Toggle(property, L.Tr(labelKey));
            else EditorGUILayout.PropertyField(property, new GUIContent(L.Tr(labelKey)), true);
        }

        void DrawBasic()
        {
            Field("displayName", "creator.displayName");
            EditorGUILayout.LabelField(" ", L.Tr("creator.displayNameIsId"), EditorStyles.wordWrappedMiniLabel);
            Field("author", "creator.author");
            Field("url", "creator.url");
            Field("description", "creator.description");
            Field("minToolVersion", "creator.minToolVersion");
            var mode = serializedObject.FindProperty("defaultMode");
            var index = Math.Max(0, Array.IndexOf(Modes, mode.stringValue));
            mode.stringValue = Modes[EditorGUILayout.Popup(L.Tr("creator.defaultMode"), index,
                new[] { L.Tr("wizard.mode.overwrite"), L.Tr("wizard.mode.separate") })];
            Field("defaultOutputFolder", "creator.defaultOutputFolder");
            Field("readme", "creator.readme");
            Field("readmeUrl", "creator.readmeUrl");
            var readmeUrl = serializedObject.FindProperty("readmeUrl").stringValue;
            if (!string.IsNullOrWhiteSpace(readmeUrl) && !WebLink.IsSafe(readmeUrl))
                EditorGUILayout.HelpBox(L.Tr("creator.readmeUrlInvalid"), MessageType.Warning);
            else if (!string.IsNullOrWhiteSpace(readmeUrl) && FpmGui.Button(L.Tr("creator.readmeUrlOpen")))
                Application.OpenURL(readmeUrl.Trim());
            Field("requiredProducts", "creator.requiredProducts");
            EditorGUILayout.Space();
        }

        void DrawTarget(PatchProject p)
        {
            var type = serializedObject.FindProperty("target.type");
            var ti = Math.Max(0, Array.IndexOf(Types, type.stringValue));
            type.stringValue = Types[EditorGUILayout.Popup(L.Tr("creator.targetType"), ti, new[] { "FBX", L.Tr("creator.texture") })];
            EditorGUILayout.PropertyField(serializedObject.FindProperty("target.key"), new GUIContent(L.Tr("creator.targetKey")));

            EditorGUILayout.PropertyField(serializedObject.FindProperty("target.outputFileName"), new GUIContent(L.Tr("creator.outputFileName")));
            EditorGUILayout.LabelField(" ", L.Tr("creator.outputFileNameHint"), EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("target.importOverridesJson"), new GUIContent(L.Tr("creator.importOverrides")));
            if (type.stringValue == TargetTypes.Texture) DrawImageDiff();
            EditorGUILayout.Space();
        }

        /// <summary>画像専用の差分（PNGのテクスチャだけ）の設定。</summary>
        void DrawImageDiff()
        {
            var enabled = serializedObject.FindProperty("target.imageDiff");
            FpmGui.Toggle(enabled, L.Tr("creator.imageDiff"));
            FpmGui.Text(L.Tr("creator.imageDiffHint"), EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(!enabled.boolValue))
            {
                FpmGui.Toggle(serializedObject.FindProperty("target.ignoreTinyDifferences"), L.Tr("creator.ignoreTiny"));
                FpmGui.Text(L.Tr("creator.ignoreTinyHint"), EditorStyles.wordWrappedMiniLabel);
            }
        }

        /// <summary>
        /// プロジェクト内ならオブジェクト欄、外ならパスの文字列で指定する。
        /// 出力の設定の種別（FBX / テクスチャ）に合うファイルだけを受け付ける。
        /// </summary>
        static void PathField(string label, SerializedProperty property, string targetType)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var current = CreatorPaths.IsAssetPath(property.stringValue) ? AssetDatabase.LoadMainAssetAtPath(property.stringValue) : null;
                if (current != null && !TargetFiles.ObjectType(targetType).IsInstanceOfType(current)) current = null;
                var picked = EditorGUILayout.ObjectField(label, current, TargetFiles.ObjectType(targetType), false);
                if (picked != current && picked != null)
                {
                    var path = AssetDatabase.GetAssetPath(picked);
                    if (TargetFiles.Matches(path, targetType)) property.stringValue = path;
                    else ShowMismatch(new[] { path }, targetType);
                }
                if (FpmGui.Button(L.Tr("common.browse")))
                {
                    var file = EditorUtility.OpenFilePanelWithFilters(label, "", TargetFiles.PanelFilters(targetType));
                    if (!string.IsNullOrEmpty(file))
                    {
                        if (TargetFiles.Matches(file, targetType)) property.stringValue = CreatorPaths.ToStored(file);
                        else ShowMismatch(new[] { file }, targetType);
                    }
                }
            }
            if (!string.IsNullOrEmpty(property.stringValue) && !CreatorPaths.IsAssetPath(property.stringValue))
                FpmGui.Info(" ", property.stringValue);
            if (!string.IsNullOrEmpty(property.stringValue) && !TargetFiles.Matches(property.stringValue, targetType))
                EditorGUILayout.HelpBox(L.Tr("creator.typeMismatchExisting", TargetFiles.DisplayName(targetType)), MessageType.Warning);
        }

        /// <summary>種別に合わないファイルを指定されたときの知らせ。</summary>
        static void ShowMismatch(System.Collections.Generic.IEnumerable<string> paths, string targetType)
        {
            EditorUtility.DisplayDialog("FBX Patch Manager",
                L.Tr("creator.typeMismatch", TargetFiles.DisplayName(targetType), string.Join("\n", paths.Select(Path.GetFileName))), "OK");
        }

        void DrawBases(PatchProject p)
        {
            for (var i = 0; i < p.bases.Count; i++)
            {
                var b = p.bases[i];
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        var label = EditorGUILayout.TextField(L.Tr("creator.baseLabel"), b.label);
                        if (label != b.label)
                        {
                            Undo.RecordObject(p, "Edit base");
                            b.label = label;
                        }
                        if (GUILayout.Button("×", GUILayout.Width(22)))
                        {
                            Undo.RecordObject(p, "Remove base");
                            p.bases.RemoveAt(i);
                            EditorUtility.SetDirty(p);
                            GUIUtility.ExitGUI();
                        }
                    }
                    FpmGui.Info(L.Tr("creator.basePath"), b.path);
                    if (!TargetFiles.Matches(b.path, p.target.type))
                        EditorGUILayout.HelpBox(L.Tr("creator.typeMismatchExisting", TargetFiles.DisplayName(p.target.type)), MessageType.Warning);
                    var full = CreatorPaths.Resolve(b.path);
                    var exists = full != null && FileStatCache.Exists(full);
                    FpmGui.Info(" ", exists ? $"{Size(b.size)}  SHA-256 {Short(b.sha256)}" : L.Tr("creator.missing"));
                    if (!string.IsNullOrEmpty(b.importedDiffPath))
                        FpmGui.Info(" ", L.Tr("creator.importedDiff", b.importedDiffPath));
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.FlexibleSpace();
                        if (FpmGui.Button(L.Tr("creator.importDiff"))) ImportDiff(p, b);
                        if (!string.IsNullOrEmpty(b.importedDiffPath) && FpmGui.Button(L.Tr("creator.clearImported")))
                        {
                            Undo.RecordObject(p, "Clear imported diff");
                            b.importedDiffPath = b.importedDiffSha256 = "";
                            EditorUtility.SetDirty(p);
                        }
                    }
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(L.Tr("creator.addSelected")))
                    AddBasesChecked(p, Selection.objects.Select(AssetDatabase.GetAssetPath).Where(s => !string.IsNullOrEmpty(s) && !AssetDatabase.IsValidFolder(s)).ToList());
                if (GUILayout.Button(L.Tr("creator.addFile")))
                {
                    var file = EditorUtility.OpenFilePanelWithFilters(L.Tr("creator.addFile"), "", TargetFiles.PanelFilters(p.target.type));
                    if (!string.IsNullOrEmpty(file)) AddBasesChecked(p, new[] { file });
                }
            }
            EditorGUILayout.Space();
        }

        /// <summary>元ファイルを足す。出力の設定の種別に合わないファイルは足さず、知らせる。</summary>
        static void AddBasesChecked(PatchProject p, System.Collections.Generic.IList<string> paths)
        {
            var skipped = paths.Where(x => !TargetFiles.Matches(x, p.target.type)).ToList();
            AddBases(p, paths.Except(skipped));
            if (skipped.Count > 0) ShowMismatch(skipped, p.target.type);
        }

        /// <summary>元ファイルを足す（種別に合わないものは足さない）。</summary>
        internal static void AddBases(PatchProject p, System.Collections.Generic.IEnumerable<string> paths)
        {
            Undo.RecordObject(p, "Add base");
            foreach (var path in paths)
            {
                if (!TargetFiles.Matches(path, p.target.type)) continue;
                var full = CreatorPaths.Resolve(CreatorPaths.ToStored(path));
                if (!File.Exists(full)) continue;
                var stored = CreatorPaths.ToStored(full);
                if (p.bases.Any(b => string.Equals(b.path, stored, StringComparison.OrdinalIgnoreCase))) continue;
                p.bases.Add(new BaseInfo
                {
                    label = Path.GetFileNameWithoutExtension(full),
                    path = stored,
                    size = new FileInfo(full).Length,
                    sha256 = Sha256Hasher.ComputeFile(full),
                    hintPath = CreatorPaths.IsAssetPath(stored) ? stored : "",
                    hintFileName = Path.GetFileName(full),
                });
            }
            EditorUtility.SetDirty(p);
        }

        static void ImportDiff(PatchProject p, BaseInfo b)
        {
            var file = EditorUtility.OpenFilePanel(L.Tr("creator.importDiff"), "", "");
            if (string.IsNullOrEmpty(file)) return;
            try
            {
                Undo.RecordObject(p, "Import diff");
                ExistingDiffImporter.Import(p, b, file, FpmServices.Engine);
                EditorUtility.DisplayDialog("FBX Patch Manager", L.Tr("creator.importDiffDone", b.label), "OK");
            }
            catch (FpmException e)
            {
                EditorUtility.DisplayDialog("FBX Patch Manager", $"{e.ShortCode}: {L.Tr("error." + e.ShortCode)}\n{e.Detail}", "OK");
            }
        }

        /// <summary>パッチの各版と、その版の改変ファイル（新しい版が上）。</summary>
        void DrawVersions(PatchProject p)
        {
            EditorGUILayout.LabelField(L.Tr("creator.versionsHint"), EditorStyles.wordWrappedMiniLabel);
            var list = serializedObject.FindProperty("versionList");
            var target = p.BuildTarget();
            // versionsは古い順（末尾が最新）。新しい版を上に出す。新旧は並びで決まるため、▲▼で並べ替えられる。
            for (var i = list.arraySize - 1; i >= 0; i--)
            {
                var item = list.GetArrayElementAtIndex(i);
                var info = p.versions[i];
                var label = item.FindPropertyRelative("version");
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.PropertyField(label, new GUIContent(L.Tr("creator.version"), L.Tr("creator.versionTooltip")));
                        if (info == target) GUILayout.Label(L.Tr("creator.buildTarget"), EditorStyles.miniBoldLabel, GUILayout.ExpandWidth(false));
                        using (new EditorGUI.DisabledScope(i == list.arraySize - 1))
                            if (GUILayout.Button(new GUIContent("▲", L.Tr("creator.versionNewer")), GUILayout.Width(22)))
                            {
                                list.MoveArrayElement(i, i + 1);
                                serializedObject.ApplyModifiedProperties();
                                GUIUtility.ExitGUI();
                            }
                        using (new EditorGUI.DisabledScope(i == 0))
                            if (GUILayout.Button(new GUIContent("▼", L.Tr("creator.versionOlder")), GUILayout.Width(22)))
                            {
                                list.MoveArrayElement(i, i - 1);
                                serializedObject.ApplyModifiedProperties();
                                GUIUtility.ExitGUI();
                            }
                        if (GUILayout.Button("×", GUILayout.Width(22)))
                        {
                            list.DeleteArrayElementAtIndex(i);
                            serializedObject.ApplyModifiedProperties();
                            GUIUtility.ExitGUI();
                        }
                    }
                    if (!PatchVersions.IsValidLabel(label.stringValue))
                        EditorGUILayout.HelpBox(L.Tr("build.invalidVersionLabel", label.stringValue, PatchVersions.MaxLabelLength), MessageType.Warning);
                    var modified = item.FindPropertyRelative("modifiedPath");
                    PathField(L.Tr("creator.modified"), modified, p.target.type);
                    var full = CreatorPaths.Resolve(modified.stringValue);
                    var exists = full != null && FileStatCache.Exists(full);
                    if (!string.IsNullOrEmpty(modified.stringValue) || info.IsBuilt)
                        FpmGui.Info(" ", exists ? Size(FileStatCache.Length(full)) : L.Tr("creator.missing"));
                    EditorGUILayout.PropertyField(item.FindPropertyRelative("notes"), new GUIContent(L.Tr("creator.releaseNotes")));
                    if (info.IsBuilt)
                    {
                        FpmGui.Info(L.Tr("creator.built"), $"{info.builtDate}  {Size(info.builtOutputSize)}  SHA-256 {Short(info.builtOutputSha256)}");
                        foreach (var d in info.builtDiffs) FpmGui.Info(" ", $"{d.label}: {Size(d.size)}");
                    }
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(L.Tr("creator.addVersion"))) AddVersion(p, null);
                if (GUILayout.Button(L.Tr("creator.addSelectedVersion")))
                {
                    var selected = Selection.activeObject != null ? AssetDatabase.GetAssetPath(Selection.activeObject) : null;
                    if (!string.IsNullOrEmpty(selected) && !AssetDatabase.IsValidFolder(selected))
                    {
                        if (TargetFiles.Matches(selected, p.target.type)) AddVersion(p, selected);
                        else ShowMismatch(new[] { selected }, p.target.type);
                    }
                }
            }
            FpmGui.Toggle(serializedObject.FindProperty("includePreviousOutputs"), L.Tr("creator.includePrevious"));
            EditorGUILayout.Space();
        }

        /// <summary>版を最新として足す。最新版のラベルがSemVerならその次（マイナー版を1つ上げる）を、そうでなければ空を仮に入れる。</summary>
        void AddVersion(PatchProject p, string modifiedPath)
        {
            serializedObject.ApplyModifiedProperties();
            Undo.RecordObject(p, "Add version");
            var latest = p.OrderedVersions().LastOrDefault();
            var next = latest == null ? "1.0.0" : "";
            if (latest != null && SemVer.TryParse(latest.version, out var v)) next = $"{v.Major}.{v.Minor + 1}.0";
            p.versions.Add(new VersionInfo { version = next, modifiedPath = modifiedPath != null ? CreatorPaths.ToStored(modifiedPath) : "" });
            EditorUtility.SetDirty(p);
            serializedObject.Update();
        }

        void DrawPrefabRule(PatchProject p)
        {
            EditorGUILayout.PropertyField(serializedObject.FindProperty("target.sourcePrefabPaths"), new GUIContent(L.Tr("creator.sourcePrefabs")), true);
            if (GUILayout.Button(L.Tr("creator.addSelectedPrefabs")))
            {
                Undo.RecordObject(p, "Add prefabs");
                foreach (var path in Selection.objects.Select(AssetDatabase.GetAssetPath).Where(s => s.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)))
                    if (!p.target.sourcePrefabPaths.Contains(path)) p.target.sourcePrefabPaths.Add(path);
                EditorUtility.SetDirty(p);
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty("target.nameRule"), new GUIContent(L.Tr("creator.nameRule")));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("target.renameMap"), new GUIContent(L.Tr("creator.renameMap")), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("target.materialMap"), new GUIContent(L.Tr("creator.materialMap")), true);
            FpmGui.Text(L.Tr("creator.materialMapHint"), EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space();
        }

        void DrawBuild(PatchProject p)
        {
            var ordered = p.OrderedVersions();
            var labels = new[] { L.Tr("creator.latest") }.Concat(ordered.Select(v => PatchVersions.Display(v.version))).ToArray();
            var current = string.IsNullOrWhiteSpace(p.buildVersion) ? 0 : ordered.FindIndex(v => v.version == p.buildVersion) + 1;
            var picked = EditorGUILayout.Popup(L.Tr("creator.buildVersion"), Math.Max(0, current), labels);
            serializedObject.FindProperty("buildVersion").stringValue = picked == 0 ? "" : ordered[picked - 1].version;
            Field("hdiffOptions", "creator.hdiffOptions");
            Field("sizeWarningRatio", "creator.sizeWarningRatio");
            Field("buildFolder", "creator.buildFolder");
            if (string.IsNullOrWhiteSpace(p.buildFolder))
                FpmGui.Info(" ", L.Tr("creator.buildFolderDefault", FpmPaths.ToProjectRelative(PatchBuilder.OutputFolder(p))));

            var creatorStatus = CreatorStatus();
            if (creatorStatus.ready)
                FpmGui.Info(creatorStatus.label, creatorStatus.detail);
            else
                EditorGUILayout.HelpBox(creatorStatus.detail, MessageType.Warning);

            using (new EditorGUILayout.HorizontalScope())
            {
                var buildTarget = p.BuildTarget();
                using (new EditorGUI.DisabledScope(buildTarget == null))
                {
                    if (GUILayout.Button(L.Tr("creator.build", PatchVersions.Display(buildTarget?.version)), GUILayout.Height(28)))
                    {
                        serializedObject.ApplyModifiedProperties();
                        Build(p);
                    }
                }
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(p.lastBuildPath) || !FileStatCache.Exists(CreatorPaths.Resolve(p.lastBuildPath))))
                {
                    if (GUILayout.Button(L.Tr("creator.testApply"), GUILayout.Height(28))) TestApply(p);
                }
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!AssetDatabase.IsValidFolder(FpmPaths.TestApplyFolder)))
                {
                    if (GUILayout.Button(L.Tr("creator.testCleanup")) &&
                        EditorUtility.DisplayDialog("FBX Patch Manager", L.Tr("creator.testCleanupConfirm", FpmPaths.TestApplyFolder), L.Tr("confirm.ok"), L.Tr("confirm.cancel")))
                        TestApplyService.Cleanup();
                }
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(p.lastBuildPath)))
                {
                    if (GUILayout.Button(L.Tr("creator.reveal"))) EditorUtility.RevealInFinder(CreatorPaths.Resolve(p.lastBuildPath));
                }
            }
            if (!string.IsNullOrEmpty(p.lastBuildPath)) FpmGui.Info(L.Tr("creator.lastBuild"), p.lastBuildPath);
            EditorGUILayout.Space();
        }

        static string WhyNot(DiffCreation.IDiffCreator c)
        {
            c.IsAvailable(out var reason);
            return reason;
        }

        static void Build(PatchProject p)
        {
            try
            {
                var result = PatchBuilder.CreateDefault().Build(p, new EditorBuildInteraction());
                EditorUtility.ClearProgressBar();
                var content = new ResultContent { Title = L.Tr("creator.buildDone", Path.GetFileName(result.PackagePath)) };
                content.Lines.Add(L.Tr("creator.buildSummary", PatchVersions.Display(result.Version), Size(result.OutputSize), Short(result.OutputSha256), result.Seconds.ToString("0.0")));
                foreach (var d in result.Diffs)
                    content.Lines.Add($"・{d.Label} ({d.Kind}{(d.Imported ? ", imported" : "")}{(d.Image ? ", " + L.Tr("creator.imageMethod") : "")}): {Size(d.Size)} ({Percent(d.Ratio)})");
                content.Lines.AddRange(result.Notes);
                content.Warnings.AddRange(result.Warnings);
                content.Paths.Add(FpmPaths.ToProjectRelative(result.PackagePath));
                ResultWindow.Show(content);
            }
            catch (OperationCanceledException)
            {
                EditorUtility.ClearProgressBar();
            }
            catch (FpmException e)
            {
                EditorUtility.ClearProgressBar();
                ResultWindow.ShowError(L.Tr("creator.buildFailed"), e);
            }
        }

        static void TestApply(PatchProject p)
        {
            try
            {
                var result = TestApplyService.Run(p, CreatorPaths.Resolve(p.lastBuildPath));
                var content = new ResultContent { Title = L.Tr("creator.testDone") };
                content.Lines.Add(L.Tr("result.success", result.Apply.OutputAssetPath, result.Apply.Seconds.ToString("0.0")));
                content.Paths.Add(result.Apply.OutputAssetPath);
                content.Warnings.AddRange(result.Apply.Warnings);
                content.Reports.AddRange(result.Prefabs);
                ResultWindow.Show(content);
            }
            catch (FpmException e)
            {
                ResultWindow.ShowError(L.Tr("creator.testFailed"), e);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        static string Short(string sha) => string.IsNullOrEmpty(sha) ? "-" : sha.Substring(0, Math.Min(16, sha.Length));

        static string Percent(double ratio) => (ratio * 100).ToString(ratio < 0.1 ? "0.0" : "0") + "%";

        static string Size(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / 1024.0 / 1024.0:0.00} MB" : $"{bytes / 1024.0:0.0} KB";
    }
}
