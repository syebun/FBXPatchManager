using System.Collections.Generic;
using System.Linq;
using System.Text;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Prefabs;
using Syebun.FbxPatchManager.Services;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.UI
{
    /// <summary>結果画面に出す内容。適用・Prefab生成・ビルドで共通に使う。</summary>
    public sealed class ResultContent
    {
        public string Title;
        public string Error;
        public List<string> Lines { get; } = new List<string>();
        /// <summary>作成・更新したファイル（クリックでProjectウィンドウで選ぶ）。</summary>
        public List<string> Paths { get; } = new List<string>();
        public List<FpmWarning> Warnings { get; } = new List<FpmWarning>();
        public List<PrefabReport> Reports { get; } = new List<PrefabReport>();

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.AppendLine(Title);
            if (Error != null) sb.AppendLine(Error);
            foreach (var l in Lines) sb.AppendLine(l);
            foreach (var p in Paths) sb.AppendLine("  " + p);
            foreach (var w in Warnings) sb.AppendLine($"{w.ShortCode}: {L.Tr("warning." + w.ShortCode)} {w.Detail}");
            foreach (var r in Reports)
            {
                sb.AppendLine();
                sb.Append(r.ToText());
            }
            sb.AppendLine();
            sb.AppendLine($"FBX Patch Manager {ToolInfo.Version} / Unity {Application.unityVersion}");
            return sb.ToString();
        }
    }

    /// <summary>結果・レポートの画面（外部仕様書10章）。作成物の一覧、警告、生成レポートを表示し、テキストでコピーできる。</summary>
    public sealed class ResultWindow : EditorWindow
    {
        ResultContent _content;
        Vector2 _scroll;
        readonly Dictionary<int, bool> _open = new Dictionary<int, bool>();

        void OnEnable()
        {
            // 結果の中身はスクリプトの再読み込みで消える。中身のないまま残らないよう、そのときは閉じる。
            EditorApplication.delayCall += () =>
            {
                if (this != null && _content == null) Close();
            };
        }

        public static void Show(ResultContent content)
        {
            var w = GetWindow<ResultWindow>(true, L.Tr("result.windowTitle"), true);
            w._content = content;
            w._open.Clear();
            w.minSize = new Vector2(520, 360);
            w.Show();
            w.Repaint();
        }

        public static void ShowError(string title, FpmException e)
        {
            var c = new ResultContent { Title = title, Error = $"{e.ShortCode}: {L.Tr("error." + e.ShortCode)}\n{e.Detail}" };
            Show(c);
        }

        void OnGUI()
        {
            if (_content == null)
            {
                EditorGUILayout.LabelField(L.Tr("result.empty"));
                return;
            }
            EditorGUILayout.LabelField(_content.Title, FpmGui.WrappedBold);
            // 横スクロールは出さず、長い文字は折り返す。
            _scroll = EditorGUILayout.BeginScrollView(_scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUI.skin.scrollView);

            if (_content.Error != null) EditorGUILayout.HelpBox(_content.Error, MessageType.Error);
            foreach (var line in _content.Lines) FpmGui.Text(line);

            if (_content.Paths.Count > 0)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField(L.Tr("result.files"), EditorStyles.boldLabel);
                foreach (var p in _content.Paths) PathButton(p);
            }

            foreach (var w in _content.Warnings)
                EditorGUILayout.HelpBox($"{w.ShortCode}: {L.Tr("warning." + w.ShortCode)}\n{w.Detail}", MessageType.Warning);

            for (var i = 0; i < _content.Reports.Count; i++)
            {
                var r = _content.Reports[i];
                EditorGUILayout.Space();
                _open.TryGetValue(i, out var open);
                var title = r.Succeeded
                    ? L.Tr("result.prefabOk", System.IO.Path.GetFileName(r.GeneratedPrefabPath), r.Warnings.Count)
                    : L.Tr(r.UpdatedInPlace ? "result.materialFailed" : "result.prefabFailed", System.IO.Path.GetFileName(r.SourcePrefabPath));
                _open[i] = EditorGUILayout.Foldout(open || !r.Succeeded, title, true);
                if (r.Succeeded) PathButton(r.GeneratedPrefabPath);
                if (_open[i]) EditorGUILayout.TextArea(r.ToText(), EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.EndScrollView();

            using (new EditorGUILayout.HorizontalScope())
            {
                if (FpmGui.Button(L.Tr("result.copy"))) EditorGUIUtility.systemCopyBuffer = _content.ToText();
                if (FpmGui.Button(L.Tr("result.openLogs"))) EditorUtility.RevealInFinder(FpmPaths.LogDirectory);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(L.Tr("common.close"), GUILayout.MinWidth(80), GUILayout.ExpandWidth(false))) Close();
            }
        }

        static void PathButton(string path)
        {
            if (GUILayout.Button(FpmGui.Wrap(path, FpmGui.WrappedLink, FpmGui.AvailableWidth()), FpmGui.WrappedLink, GUILayout.MaxWidth(FpmGui.AvailableWidth())))
            {
                var asset = AssetDatabase.LoadMainAssetAtPath(path);
                if (asset != null)
                {
                    Selection.activeObject = asset;
                    EditorGUIUtility.PingObject(asset);
                }
                else
                {
                    EditorUtility.RevealInFinder(FpmPaths.ToFull(path));
                }
            }
        }
    }
}
