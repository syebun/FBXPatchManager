using System;
using System.IO;
using System.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Importing;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Logging;
using Syebun.FbxPatchManager.Prefabs;
using Syebun.FbxPatchManager.Services;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.UI
{
    /// <summary>出力FBXとPrefabを指定してPrefabを生成する画面（外部仕様書9.7）。</summary>
    public sealed class PrefabGeneratorWindow : EditorWindow
    {
        // EditorPrefsはScriptableObjectの初期化中に読めないため、OnEnableで作る。
        PrefabGeneratorModel _model;
        Vector2 _scroll;
        string _message;

        [MenuItem("Tools/FBX Patch Manager/Generate Prefabs", priority = 102)]
        public static void Open() => Open(null, null);

        /// <summary>開く。出力FBXとPrefabを渡すと、入った状態で開く（右クリックから）。</summary>
        public static void Open(string outputPath, string[] prefabPaths)
        {
            var w = GetWindow<PrefabGeneratorWindow>();
            w.titleContent = new GUIContent(L.Tr("prefabGen.title"));
            w.minSize = new Vector2(560, 420);
            w._model = new PrefabGeneratorModel();
            w._message = null;
            if (outputPath != null) w._model.SetOutput(outputPath);
            foreach (var p in prefabPaths ?? new string[0]) w.Add(p);
            w.Show();
        }

        void OnEnable()
        {
            if (_model == null) _model = new PrefabGeneratorModel();
            PatchImportWatcher.PatchesChanged += OnPatchesChanged;
        }

        void OnDisable() => PatchImportWatcher.PatchesChanged -= OnPatchesChanged;

        /// <summary>使っているパッチが上書きされたら、新しい内容を読み直す。</summary>
        void OnPatchesChanged(IReadOnlyCollection<string> paths)
        {
            _model?.ReloadPatch(paths);
            Repaint();
        }

        void OnGUI()
        {
            if (_model == null) _model = new PrefabGeneratorModel();
            // ラベル幅はウィンドウ幅に合わせる。横スクロールは出さず、長い文字は折り返す。
            var labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Clamp(position.width * 0.3f, 110, 200);
            EditorGUILayout.HelpBox(L.Tr("prefabGen.hint"), MessageType.None);
            _scroll = EditorGUILayout.BeginScrollView(_scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUI.skin.scrollView);

            var output = ModelField(L.Tr("prefabGen.output"), _model.OutputPath);
            if (output != _model.OutputPath) _model.SetOutput(output);
            if (_model.Record != null)
                EditorGUILayout.LabelField(" ", L.Tr("prefabGen.fromRecord", _model.Record.PatchId, PatchVersions.Display(_model.Record.PatchVersion)), EditorStyles.miniLabel);

            EditorGUILayout.Space();
            DrawSources();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(L.Tr("prefabGen.options"), EditorStyles.boldLabel);
            var patch = (FbxPatchAsset)EditorGUILayout.ObjectField(L.Tr("prefabGen.patch"), _model.Patch, typeof(FbxPatchAsset), false);
            if (patch != _model.Patch) _model.SetPatch(patch);
            _model.NameRule = EditorGUILayout.TextField(L.Tr("prefabGen.nameRule"), _model.NameRule);
            EditorGUILayout.LabelField(" ", "{SourcePrefab} {OutputName} {PatchName} {Version}", EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                _model.DestinationFolder = EditorGUILayout.TextField(L.Tr("prefabGen.destination"), _model.DestinationFolder);
                if (GUILayout.Button("…", GUILayout.Width(24))) PickFolder();
            }
            if (string.IsNullOrWhiteSpace(_model.DestinationFolder))
                EditorGUILayout.LabelField(" ", L.Tr("prefabGen.destinationDefault"), EditorStyles.wordWrappedMiniLabel);
            var matching = EditorGUILayout.Popup(L.Tr("wizard.prefab.matching"), _model.Matching == ObjectMatching.ByName ? 1 : 0,
                new[] { L.Tr("wizard.prefab.byHierarchy"), L.Tr("wizard.prefab.byName") });
            _model.Matching = matching == 1 ? ObjectMatching.ByName : ObjectMatching.ByHierarchy;
            _model.KeepVariantChain = FpmGui.Toggle(_model.KeepVariantChain, L.Tr("wizard.prefab.keepChain"));
            _model.ClearBlueprintId = FpmGui.Toggle(_model.ClearBlueprintId, L.Tr("wizard.prefab.clearBlueprint"));
            _model.FixBlendShapeIndices = FpmGui.Toggle(_model.FixBlendShapeIndices, L.Tr("settings.fixBlendShapeIndices"));
            EditorGUILayout.EndScrollView();

            EditorGUILayout.Space();
            var problem = _model.Problem;
            if (_message != null) EditorGUILayout.HelpBox(_message, MessageType.Warning);
            else if (problem != null) EditorGUILayout.HelpBox(L.Tr(problem), MessageType.Info);
            using (new EditorGUI.DisabledScope(problem != null))
            {
                if (GUILayout.Button(L.Tr("prefabGen.run"), GUILayout.Height(28))) Run();
            }
            EditorGUIUtility.labelWidth = labelWidth;
        }

        void DrawSources()
        {
            EditorGUILayout.LabelField(L.Tr("prefabGen.sources"), EditorStyles.boldLabel);
            if (_model.Sources.Count == 0) EditorGUILayout.LabelField(L.Tr("prefabGen.noSources"), EditorStyles.wordWrappedMiniLabel);
            PrefabSource remove = null;
            foreach (var s in _model.Sources)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    s.Selected = FpmGui.Toggle(s.Selected, $"{s.PrefabPath}  ({s.Kind}{(s.IsDefault ? ", " + L.Tr("wizard.prefab.default") : "")})", 30);
                    if (GUILayout.Button("×", GUILayout.Width(22))) remove = s;
                }
                using (new EditorGUI.IndentLevelScope())
                {
                    // 参照しているFBXが複数あるときだけ選べるようにする。選択肢はファイル名にし、下に全体のパスを出す。
                    if (s.Originals.Count > 1)
                    {
                        var names = s.Originals.Select((o, i) => $"{i + 1}. {System.IO.Path.GetFileName(o)}").ToArray();
                        var index = EditorGUILayout.Popup(L.Tr("prefabGen.original"), s.OriginalIndex, names);
                        if (index != s.OriginalIndex) _model.SetOriginalIndex(s, index);
                        EditorGUILayout.LabelField(" ", s.Original ?? "-", EditorStyles.wordWrappedMiniLabel);
                    }
                    else
                    {
                        EditorGUILayout.LabelField(L.Tr("prefabGen.original"), s.Original ?? "-", EditorStyles.wordWrappedMiniLabel);
                    }
                }
            }
            if (remove != null) _model.RemoveSource(remove);

            using (new EditorGUILayout.HorizontalScope())
            {
                var added = (GameObject)EditorGUILayout.ObjectField(L.Tr("wizard.prefab.add"), null, typeof(GameObject), false);
                if (added != null) Add(AssetDatabase.GetAssetPath(added));
                if (GUILayout.Button(L.Tr("prefabGen.addSelected"), GUILayout.ExpandWidth(false)))
                    foreach (var p in Selection.assetGUIDs.Select(AssetDatabase.GUIDToAssetPath).Where(PrefabGeneratorModel.IsPrefab)) Add(p);
            }
        }

        void Add(string path)
        {
            if (_model.AddSource(path)) _message = null;
            else _message = PrefabGeneratorModel.IsPrefab(path) ? L.Tr("prefabGen.noModelRef", path) : L.Tr("prefabGen.notPrefab", path);
        }

        string ModelField(string label, string path)
        {
            var current = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var picked = (GameObject)EditorGUILayout.ObjectField(label, current, typeof(GameObject), false);
            if (picked == current) return path;
            _message = null;
            if (picked == null) return null;
            var newPath = AssetDatabase.GetAssetPath(picked);
            if (PrefabGeneratorModel.IsModel(newPath)) return newPath;
            _message = L.Tr("prefabGen.notModel");
            return path;
        }

        void PickFolder()
        {
            var full = EditorUtility.OpenFolderPanel(L.Tr("prefabGen.destination"), "Assets", "");
            if (string.IsNullOrEmpty(full)) return;
            var rel = FpmPaths.ToProjectRelative(full);
            if (rel == "Assets" || rel.StartsWith("Assets/", StringComparison.Ordinal)) _model.DestinationFolder = rel;
            else _message = L.Tr("prefabGen.destinationOutside");
        }

        void Run()
        {
            try
            {
                ResultWindow.Show(_model.Generate());
                // 適用記録に生成物を加えたときは、パッチ管理ウィンドウの表示も最新にする。
                PatchManagerWindow.RefreshOpenWindows();
            }
            catch (FpmException e)
            {
                ResultWindow.ShowError(L.Tr("result.prefabFailed", ""), e);
            }
            catch (Exception e)
            {
                FpmLog.Error("prefab generation failed: " + e);
                _message = e.Message;
            }
        }
    }
}
