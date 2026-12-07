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
        static readonly string[] Modes = { ApplyModes.Overwrite, ApplyModes.Separate };
        static readonly string[] Types = { TargetTypes.Fbx, TargetTypes.Texture };

        bool _showBasic = true, _showTarget = true, _showBases = true, _showVersions = true, _showPrefab, _showBuild = true;

        PatchProject Project => (PatchProject)target;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var p = Project;

            EditorGUILayout.LabelField(string.IsNullOrEmpty(p.displayName) ? p.name : p.displayName, EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(L.Tr("creator.notDistributed"), MessageType.None);

            _showBasic = EditorGUILayout.BeginFoldoutHeaderGroup(_showBasic, L.Tr("creator.section.basic"));
            if (_showBasic) DrawBasic();
            EditorGUILayout.EndFoldoutHeaderGroup();

            _showTarget = EditorGUILayout.BeginFoldoutHeaderGroup(_showTarget, L.Tr("creator.section.target"));
            if (_showTarget) DrawTarget(p);
            EditorGUILayout.EndFoldoutHeaderGroup();

            _showBases = EditorGUILayout.BeginFoldoutHeaderGroup(_showBases, L.Tr("creator.section.bases"));
            if (_showBases) DrawBases(p);
            EditorGUILayout.EndFoldoutHeaderGroup();

            _showVersions = EditorGUILayout.BeginFoldoutHeaderGroup(_showVersions, L.Tr("creator.section.versions", p.versions.Count));
            if (_showVersions) DrawVersions(p);
            EditorGUILayout.EndFoldoutHeaderGroup();

            if (p.target.type == TargetTypes.Fbx)
            {
                _showPrefab = EditorGUILayout.BeginFoldoutHeaderGroup(_showPrefab, L.Tr("creator.section.prefab"));
                if (_showPrefab) DrawPrefabRule(p);
                EditorGUILayout.EndFoldoutHeaderGroup();
            }

            _showBuild = EditorGUILayout.BeginFoldoutHeaderGroup(_showBuild, L.Tr("creator.section.build"));
            if (_showBuild) DrawBuild(p);
            EditorGUILayout.EndFoldoutHeaderGroup();

            serializedObject.ApplyModifiedProperties();
        }

        void Field(string name, string labelKey)
        {
            EditorGUILayout.PropertyField(serializedObject.FindProperty(name), new GUIContent(L.Tr(labelKey)), true);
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
            EditorGUILayout.PropertyField(serializedObject.FindProperty("target.importOverridesJson"), new GUIContent(L.Tr("creator.importOverrides")));
            EditorGUILayout.Space();
        }

        /// <summary>プロジェクト内ならオブジェクト欄、外ならパスの文字列で指定する。</summary>
        static void PathField(string label, SerializedProperty property, string targetType)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var current = CreatorPaths.IsAssetPath(property.stringValue) ? AssetDatabase.LoadMainAssetAtPath(property.stringValue) : null;
                var picked = EditorGUILayout.ObjectField(label, current, typeof(Object), false);
                if (picked != current && picked != null) property.stringValue = AssetDatabase.GetAssetPath(picked);
                if (GUILayout.Button(L.Tr("common.browse"), GUILayout.Width(70)))
                {
                    var file = EditorUtility.OpenFilePanel(label, "", targetType == TargetTypes.Fbx ? "fbx" : "");
                    if (!string.IsNullOrEmpty(file)) property.stringValue = CreatorPaths.ToStored(file);
                }
            }
            if (!string.IsNullOrEmpty(property.stringValue) && !CreatorPaths.IsAssetPath(property.stringValue))
                EditorGUILayout.LabelField(" ", property.stringValue, EditorStyles.miniLabel);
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
                    EditorGUILayout.LabelField(L.Tr("creator.basePath"), b.path, EditorStyles.wordWrappedMiniLabel);
                    var full = CreatorPaths.Resolve(b.path);
                    var exists = full != null && File.Exists(full);
                    EditorGUILayout.LabelField(" ", exists
                        ? $"{Size(b.size)}  SHA-256 {Short(b.sha256)}"
                        : L.Tr("creator.missing"), EditorStyles.miniLabel);
                    if (!string.IsNullOrEmpty(b.importedDiffPath))
                        EditorGUILayout.LabelField(" ", L.Tr("creator.importedDiff", b.importedDiffPath), EditorStyles.miniLabel);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.FlexibleSpace();
                        if (GUILayout.Button(L.Tr("creator.importDiff"), GUILayout.Width(170))) ImportDiff(p, b);
                        if (!string.IsNullOrEmpty(b.importedDiffPath) && GUILayout.Button(L.Tr("creator.clearImported"), GUILayout.Width(110)))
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
                if (GUILayout.Button(L.Tr("creator.addSelected"))) AddBases(p, Selection.objects.Select(AssetDatabase.GetAssetPath).Where(s => !string.IsNullOrEmpty(s) && !AssetDatabase.IsValidFolder(s)));
                if (GUILayout.Button(L.Tr("creator.addFile")))
                {
                    var file = EditorUtility.OpenFilePanel(L.Tr("creator.addFile"), "", "");
                    if (!string.IsNullOrEmpty(file)) AddBases(p, new[] { file });
                }
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty("includePreviousOutputs"), new GUIContent(L.Tr("creator.includePrevious")));
            EditorGUILayout.Space();
        }

        internal static void AddBases(PatchProject p, System.Collections.Generic.IEnumerable<string> paths)
        {
            Undo.RecordObject(p, "Add base");
            foreach (var path in paths)
            {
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
            var list = serializedObject.FindProperty("versions");
            var target = p.BuildTarget();
            var order = Enumerable.Range(0, list.arraySize)
                .OrderByDescending(i => SemVer.TryParse(list.GetArrayElementAtIndex(i).FindPropertyRelative("version").stringValue, out var v) ? v : default)
                .ToList();
            foreach (var i in order)
            {
                var item = list.GetArrayElementAtIndex(i);
                var info = p.versions[i];
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.PropertyField(item.FindPropertyRelative("version"), new GUIContent(L.Tr("creator.version")));
                        if (info == target) GUILayout.Label(L.Tr("creator.buildTarget"), EditorStyles.miniBoldLabel, GUILayout.Width(80));
                        if (GUILayout.Button("×", GUILayout.Width(22)))
                        {
                            list.DeleteArrayElementAtIndex(i);
                            serializedObject.ApplyModifiedProperties();
                            GUIUtility.ExitGUI();
                        }
                    }
                    var modified = item.FindPropertyRelative("modifiedPath");
                    PathField(L.Tr("creator.modified"), modified, p.target.type);
                    var full = CreatorPaths.Resolve(modified.stringValue);
                    var exists = full != null && File.Exists(full);
                    if (!string.IsNullOrEmpty(modified.stringValue) || info.IsBuilt)
                        EditorGUILayout.LabelField(" ", exists ? Size(new FileInfo(full).Length) : L.Tr("creator.missing"), EditorStyles.miniLabel);
                    EditorGUILayout.PropertyField(item.FindPropertyRelative("notes"), new GUIContent(L.Tr("creator.releaseNotes")));
                    if (info.IsBuilt)
                    {
                        EditorGUILayout.LabelField(L.Tr("creator.built"), $"{info.builtDate}  {Size(info.builtOutputSize)}  SHA-256 {Short(info.builtOutputSha256)}", EditorStyles.miniLabel);
                        foreach (var d in info.builtDiffs) EditorGUILayout.LabelField(" ", $"{d.label}: {Size(d.size)}", EditorStyles.miniLabel);
                    }
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(L.Tr("creator.addVersion"))) AddVersion(p, null);
                if (GUILayout.Button(L.Tr("creator.addSelectedVersion")))
                {
                    var selected = Selection.activeObject != null ? AssetDatabase.GetAssetPath(Selection.activeObject) : null;
                    if (!string.IsNullOrEmpty(selected) && !AssetDatabase.IsValidFolder(selected)) AddVersion(p, selected);
                }
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty("includePreviousOutputs"), new GUIContent(L.Tr("creator.includePrevious")));
            EditorGUILayout.Space();
        }

        /// <summary>版を足す。版番号は最新版の次（マイナー版を1つ上げる）を仮に入れる。</summary>
        void AddVersion(PatchProject p, string modifiedPath)
        {
            serializedObject.ApplyModifiedProperties();
            Undo.RecordObject(p, "Add version");
            var latest = p.OrderedVersions().LastOrDefault();
            var next = "1.0.0";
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
            EditorGUILayout.Space();
        }

        void DrawBuild(PatchProject p)
        {
            var ordered = p.OrderedVersions();
            var labels = new[] { L.Tr("creator.latest") }.Concat(ordered.Select(v => "v" + v.version)).ToArray();
            var current = string.IsNullOrWhiteSpace(p.buildVersion) ? 0 : ordered.FindIndex(v => v.version == p.buildVersion) + 1;
            var picked = EditorGUILayout.Popup(L.Tr("creator.buildVersion"), Math.Max(0, current), labels);
            serializedObject.FindProperty("buildVersion").stringValue = picked == 0 ? "" : ordered[picked - 1].version;
            Field("hdiffOptions", "creator.hdiffOptions");
            Field("sizeWarningRatio", "creator.sizeWarningRatio");
            Field("buildFolder", "creator.buildFolder");
            if (string.IsNullOrWhiteSpace(p.buildFolder))
                EditorGUILayout.LabelField(" ", L.Tr("creator.buildFolderDefault", FpmPaths.ToProjectRelative(PatchBuilder.OutputFolder(p))), EditorStyles.miniLabel);

            var creator = FpmServices.Discover<IDiffCreator>().FirstOrDefault(c => c.IsAvailable(out _)) ??
                          FpmServices.Discover<IDiffCreator>().FirstOrDefault();
            if (creator != null && creator.IsAvailable(out var where))
                EditorGUILayout.LabelField(L.Tr("creator.creatorReady", creator.Name), where, EditorStyles.miniLabel);
            else
                EditorGUILayout.HelpBox(L.Tr("creator.creatorMissing") + (creator != null ? "\n" + WhyNot(creator) : ""), MessageType.Warning);

            using (new EditorGUILayout.HorizontalScope())
            {
                var buildTarget = p.BuildTarget();
                using (new EditorGUI.DisabledScope(buildTarget == null))
                {
                    if (GUILayout.Button(L.Tr("creator.build", buildTarget?.version ?? "-"), GUILayout.Height(28)))
                    {
                        serializedObject.ApplyModifiedProperties();
                        Build(p);
                    }
                }
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(p.lastBuildPath) || !File.Exists(CreatorPaths.Resolve(p.lastBuildPath))))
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
            if (!string.IsNullOrEmpty(p.lastBuildPath)) EditorGUILayout.LabelField(L.Tr("creator.lastBuild"), p.lastBuildPath, EditorStyles.miniLabel);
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
                content.Lines.Add(L.Tr("creator.buildSummary", result.Version, Size(result.OutputSize), Short(result.OutputSha256), result.Seconds.ToString("0.0")));
                foreach (var d in result.Diffs)
                    content.Lines.Add($"・{d.Label} ({d.Kind}{(d.Imported ? ", imported" : "")}): {Size(d.Size)} ({d.Ratio * 100:0}%)");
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

        static string Size(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / 1024.0 / 1024.0:0.00} MB" : $"{bytes / 1024.0:0.0} KB";
    }
}
