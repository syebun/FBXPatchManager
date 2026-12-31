using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Core.Package;
using Syebun.FbxPatchManager.Core.State;
using Syebun.FbxPatchManager.Importing;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Services;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Syebun.FbxPatchManager.UI
{
    /// <summary>
    /// パッチ管理ウィンドウ（外部仕様書10章）。左にプロジェクト内の全パッチと状態の一覧、右に選んだパッチの適用画面（ApplyPanel）を並べる。
    /// 適用・更新・元に戻す・Prefab生成・READMEは右側で行う。
    /// 同じIDのパッチが複数あるときは最新版だけを一覧に出し、古いものの削除を提案する（内部設計書10章）。
    /// </summary>
    public sealed class PatchManagerWindow : EditorWindow
    {
        sealed class Entry
        {
            public string Path;
            public FbxPatchAsset Asset;
            public ApplyWizardModel Model;
            public List<string> OlderPaths = new List<string>();
            public string Error;
            public bool Invalid;
        }

        [SerializeField] string selectedPath;
        // Unityは保存したリストを空のリストとして戻すため、空なら絞り込みなしとして扱う（HasFilter）。
        [SerializeField] List<string> filter;

        bool HasFilter => filter != null && filter.Count > 0;

        readonly List<Entry> _entries = new List<Entry>();
        ListView _list;
        ApplyPanel _panel;
        VisualElement _olderBox;
        Label _olderLabel;
        Button _showAll;
        // 再読み込みのときUnityは非公開のフィールドも引き継ぐが、一覧の中身（Entry）は引き継げない。
        // 「読み込み済み」だけが残って一覧が空にならないよう、引き継がない。
        [NonSerialized] bool _loaded;

        [MenuItem("Tools/FBX Patch Manager/Patch Manager", priority = 100)]
        public static void Open() => Open((IEnumerable<string>)null);

        /// <summary>開く。filterを渡すと、そのパッチだけを一覧に出す（右クリックの「当てられるパッチを探す」から）。</summary>
        public static void Open(IEnumerable<string> filter)
        {
            var w = ShowWindow();
            w.filter = filter?.ToList();
            w.Refresh();
            if (w.HasFilter) w.Select(w.filter[0], null);
        }

        /// <summary>開いて、そのパッチを選んだ状態にする。manualSourcePathを渡すと、そのファイルを適用元として照合する。</summary>
        public static void Open(string patchAssetPath, string manualSourcePath = null)
        {
            var w = ShowWindow();
            if (!w._loaded || !w._entries.Any(e => e.Path == patchAssetPath)) w.Refresh();
            w.Select(patchAssetPath, manualSourcePath);
        }

        /// <summary>開いているパッチ管理ウィンドウを、最新の状態に作り直す（Prefab生成など、ほかの画面で記録が変わったとき）。</summary>
        public static void RefreshOpenWindows()
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<PatchManagerWindow>())
            {
                if (!w._loaded) continue;
                w.RefreshList();
                w._panel?.Reload();
            }
        }

        static PatchManagerWindow ShowWindow()
        {
            var w = GetWindow<PatchManagerWindow>();
            w.titleContent = new GUIContent(L.Tr("manager.title"));
            w.minSize = new Vector2(820, 520);
            w.Show();
            return w;
        }

        void CreateGUI()
        {
            var root = rootVisualElement;
            root.Clear();

            var toolbar = new Toolbar();
            toolbar.Add(new ToolbarButton(Refresh) { text = L.Tr("manager.refresh") });
            toolbar.Add(new ToolbarButton(ImportFromDisk) { text = L.Tr("manager.import") });
            _showAll = new ToolbarButton(() =>
            {
                filter = null;
                Refresh();
            }) { text = L.Tr("manager.showAll") };
            toolbar.Add(_showAll);
            root.Add(toolbar);

            var split = new TwoPaneSplitView(0, 260, TwoPaneSplitViewOrientation.Horizontal) { style = { flexGrow = 1 } };
            root.Add(split);

            // 名前が長いパッチは折り返して全部見せるため、行の高さは中身に合わせる。
            _list = new ListView(_entries, 38, MakeItem, BindItem)
            {
                selectionType = SelectionType.Single,
                virtualizationMethod = CollectionVirtualizationMethod.DynamicHeight,
                horizontalScrollingEnabled = false,
                style = { flexGrow = 1, minWidth = 180 },
            };
            _list.selectionChanged += items =>
            {
                var e = items.OfType<Entry>().FirstOrDefault();
                if (e != null && e.Path != _panel.PatchPath) Select(e.Path, null, false);
            };
            split.Add(_list);

            var right = new VisualElement { style = { flexGrow = 1 } };
            _olderBox = new VisualElement { style = { marginLeft = 12, marginRight = 12, marginTop = 6, display = DisplayStyle.None } };
            _olderLabel = new Label { style = { whiteSpace = WhiteSpace.Normal } };
            var olderHelp = new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
            _olderLabel.style.flexGrow = 1;
            _olderLabel.style.flexShrink = 1;
            _olderLabel.style.minWidth = 0;
            olderHelp.Add(_olderLabel);
            olderHelp.Add(new Button(DeleteOlder) { text = L.Tr("manager.deleteOlder"), style = { flexShrink = 0 } });
            _olderBox.Add(olderHelp);
            right.Add(_olderBox);
            _panel = new ApplyPanel();
            _panel.Changed += () => RefreshList();
            right.Add(_panel);
            split.Add(right);

            if (!_loaded) ScheduleFirstRefresh();
            else RebuildList();
            if (!string.IsNullOrEmpty(selectedPath)) Select(selectedPath, null);
            else _panel.Reload();
        }

        /// <summary>
        /// 最初の一覧作成を、Unityの読み込みやコンパイルが終わってから行う（再読み込み直後は検索結果が空になることがあるため）。
        /// </summary>
        void ScheduleFirstRefresh(int attempt = 0)
        {
            var due = EditorApplication.timeSinceStartup + (attempt == 0 ? 0 : 0.5);
            EditorApplication.CallbackFunction tick = null;
            tick = () =>
            {
                if (EditorApplication.timeSinceStartup < due) return;
                EditorApplication.update -= tick;
                if (this == null) return;
                if (EditorApplication.isUpdating || EditorApplication.isCompiling)
                {
                    ScheduleFirstRefresh(attempt);
                    return;
                }
                Refresh();
                // 読み込み直後はパッチのアセットがまだ読めず、一覧が空になることがある。少し待って何度か試す。
                if (_entries.Count == 0 && attempt < 5) ScheduleFirstRefresh(attempt + 1);
            };
            EditorApplication.update += tick;
        }

        void OnEnable()
        {
            EditorApplication.projectChanged += OnProjectChanged;
            PatchImportWatcher.PatchesChanged += OnPatchesChanged;
        }

        void OnDisable()
        {
            EditorApplication.projectChanged -= OnProjectChanged;
            PatchImportWatcher.PatchesChanged -= OnPatchesChanged;
        }

        /// <summary>
        /// .fbxpatchが取り込み直された（同じパスへの上書きを含む）・削除された・移動したとき。
        /// 一覧を作り直し、表示中のパッチが変わっていれば右側も読み直す。
        /// </summary>
        void OnPatchesChanged(IReadOnlyCollection<string> paths)
        {
            if (!_loaded || _list == null) return;
            RefreshList();
            if (_panel == null || EnsureShownExists(paths)) return;
            var shown = _panel.PatchPath;
            if (!string.IsNullOrEmpty(shown) && paths.Contains(shown, StringComparer.OrdinalIgnoreCase)) _panel.Reload();
        }

        /// <summary>
        /// 右側に出しているパッチが削除・移動されていたら、一覧の先頭を出す（なければ空）。
        /// フォルダごと消したときは、中の.fbxpatchが個別に知らされないことがあるため、ここで確かめる。
        /// </summary>
        /// <returns>出すパッチを替えたか</returns>
        /// <param name="preferred">右側が空のときに優先して出すパッチ（追加されたものなど）</param>
        bool EnsureShownExists(IEnumerable<string> preferred = null)
        {
            if (_panel == null) return false;
            var shown = _panel.PatchPath;
            if (string.IsNullOrEmpty(shown))
            {
                // 何も出していない（パッチが1つもなかった）ところへパッチが増えたら、それを出す。
                if (_entries.Count == 0) return false;
                var added = preferred?.Select(p => _entries.FirstOrDefault(e => string.Equals(e.Path, p, StringComparison.OrdinalIgnoreCase)))
                    .FirstOrDefault(e => e != null && !e.Invalid);
                var pick = added ?? _entries.FirstOrDefault(e => !e.Invalid) ?? _entries[0];
                Select(pick.Path, null);
                return true;
            }
            if (AssetDatabase.LoadAssetAtPath<FbxPatchAsset>(shown) != null)
            {
                // 出しているパッチより新しい版が追加され、一覧では古い版にまとめられた。新しい版を出す。
                if (_entries.Any(e => string.Equals(e.Path, shown, StringComparison.OrdinalIgnoreCase))) return false;
                var newer = _entries.FirstOrDefault(e => e.OlderPaths.Any(p => string.Equals(p, shown, StringComparison.OrdinalIgnoreCase)));
                if (newer == null) return false;
                Select(newer.Path, null);
                return true;
            }
            var first = _entries.FirstOrDefault(e => !e.Invalid);
            selectedPath = null;
            if (first != null) Select(first.Path, null);
            else _panel.Load(null);
            return true;
        }

        /// <summary>プロジェクト内のパッチが増えた・減ったときだけ一覧を作り直す（検出は重いため、ほかの変更では作り直さない）。</summary>
        void OnProjectChanged()
        {
            if (!_loaded || _list == null) return;
            var now = new HashSet<string>(FindPatchPaths());
            var shown = new HashSet<string>(_entries.SelectMany(e => new[] { e.Path }.Concat(e.OlderPaths)));
            var added = now.Except(shown).ToList();
            if (!now.SetEquals(shown)) RefreshList();
            EnsureShownExists(added);
        }

        static IEnumerable<string> FindPatchPaths() => AssetDatabase.FindAssets("t:" + nameof(FbxPatchAsset))
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(PatchPackage.IsPatchFile);

        void OnFocus()
        {
            // 再読み込みの後などで一覧が空のままなら、作り直す。
            if (_list != null && _entries.Count == 0 && !EditorApplication.isUpdating && !EditorApplication.isCompiling) RefreshList();
        }

        VisualElement MakeItem()
        {
            var item = new VisualElement { style = { paddingLeft = 6, paddingRight = 4, paddingTop = 3, paddingBottom = 3, justifyContent = Justify.Center } };
            item.Add(new Label { name = "name", style = { unityFontStyleAndWeight = FontStyle.Bold, whiteSpace = WhiteSpace.Normal } });
            item.Add(new Label { name = "state", style = { fontSize = 10, color = new Color(0.6f, 0.6f, 0.6f), whiteSpace = WhiteSpace.Normal } });
            return item;
        }

        void BindItem(VisualElement item, int index)
        {
            var e = _entries[index];
            var name = item.Q<Label>("name");
            var state = item.Q<Label>("state");
            if (e.Asset == null)
            {
                // 取り込み直しの途中などで、古いアセットが破棄されている。次の作り直しまで名前だけ出す。
                name.text = Path.GetFileName(e.Path);
                state.text = "";
                return;
            }
            if (e.Invalid)
            {
                name.text = Path.GetFileName(e.Path);
                state.text = L.Tr("manager.invalid");
                state.style.color = new Color(0.9f, 0.4f, 0.4f);
                return;
            }
            name.text = $"{e.Asset.DisplayName}  {PatchVersions.Display(e.Asset.Version)}";
            if (e.Error != null)
            {
                state.text = L.Tr("manager.error");
                state.style.color = new Color(0.9f, 0.4f, 0.4f);
                return;
            }
            var s = e.Model?.Status?.State ?? TargetState.NoBase;
            state.text = L.Tr("stateName." + s) + (e.OlderPaths.Count > 0 ? "  " + L.Tr("manager.hasOlder") : "");
            state.style.color = s == TargetState.UpdateAvailable ? new Color(0.95f, 0.7f, 0.3f)
                : s == TargetState.Applied ? new Color(0.45f, 0.8f, 0.45f)
                : s == TargetState.NoBase || s == TargetState.UnknownContent ? new Color(0.9f, 0.4f, 0.4f)
                : new Color(0.6f, 0.6f, 0.6f);
        }

        /// <summary>一覧を作り直す（全パッチの状態を検出し直す）。選択は保つ。</summary>
        void Refresh()
        {
            RefreshList();
            if (_panel != null && string.IsNullOrEmpty(_panel.PatchPath) && _entries.Count > 0 && !_entries[0].Invalid)
                Select(_entries[0].Path, null);
            else _panel?.Reload();
        }

        void RefreshList()
        {
            _loaded = true;
            _entries.Clear();
            var assets = FindPatchPaths()
                .Select(p => (path: p, asset: AssetDatabase.LoadAssetAtPath<FbxPatchAsset>(p)))
                .Where(x => x.asset != null)
                .ToList();
            var filterSet = HasFilter ? new HashSet<string>(filter) : null;

            var groups = assets.Where(x => x.asset.IsValid).GroupBy(x => x.asset.PatchId).ToList();
            try
            {
                for (var i = 0; i < groups.Count; i++)
                {
                    // 新しい順。新旧はマニフェストの並び順（versionOrder）で、ない古いパッチはSemVerで比べる。
                    var ordered = groups[i].OrderByDescending(x => x.asset.Manifest, Comparer<PatchManifest>.Create(PatchVersions.Compare))
                        // 同じ版なら、種別に合う拡張子のもの（テクスチャを.fbxpatchで配っていた頃のファイルより、新しい.texpatch）を使う。
                        .ThenByDescending(x => x.path.EndsWith(PatchPackage.ExtensionFor(x.asset.Manifest.Target.Type), StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    var newest = ordered[0];
                    if (filterSet != null && !groups[i].Any(x => filterSet.Contains(x.path))) continue;
                    EditorUtility.DisplayProgressBar(L.Tr("progress.title"), L.Tr("manager.detecting", newest.asset.DisplayName), (float)i / groups.Count);
                    var entry = new Entry { Path = newest.path, Asset = newest.asset, OlderPaths = ordered.Skip(1).Select(x => x.path).ToList() };
                    try
                    {
                        entry.Model = ApplyWizardModel.Load(newest.path);
                        entry.Model.Detect();
                    }
                    catch (FpmException e)
                    {
                        entry.Error = $"{e.ShortCode}: {L.Tr("error." + e.ShortCode)} {e.Detail}";
                    }
                    _entries.Add(entry);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            _entries.Sort((a, b) => string.Compare(a.Asset.DisplayName, b.Asset.DisplayName, StringComparison.CurrentCultureIgnoreCase));
            foreach (var x in assets.Where(x => !x.asset.IsValid))
                if (filterSet == null || filterSet.Contains(x.path)) _entries.Add(new Entry { Path = x.path, Asset = x.asset, Invalid = true });
            RebuildList();
        }

        void RebuildList()
        {
            if (_list == null) return;
            _list.itemsSource = _entries;
            _list.Rebuild();
            _showAll.style.display = HasFilter ? DisplayStyle.Flex : DisplayStyle.None;
            var index = _entries.FindIndex(e => e.Path == selectedPath);
            if (index >= 0) _list.SetSelectionWithoutNotify(new[] { index });
            UpdateOlderBox();
        }

        /// <summary>パッチを選び、右側に表示する。一覧にない古い版を指定したときは、そのまま右側に出す。</summary>
        void Select(string path, string manualSource, bool syncList = true)
        {
            selectedPath = path;
            if (_panel == null) return;
            if (syncList && _list != null)
            {
                var index = _entries.FindIndex(e => e.Path == path);
                if (index >= 0)
                {
                    _list.SetSelectionWithoutNotify(new[] { index });
                    _list.ScrollToItem(index);
                }
                else _list.ClearSelection();
            }
            _panel.Load(path, manualSource);
            UpdateOlderBox();
        }

        void UpdateOlderBox()
        {
            if (_olderBox == null) return;
            var e = _entries.FirstOrDefault(x => x.Path == selectedPath);
            var show = e != null && e.OlderPaths.Count > 0;
            _olderBox.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (show) _olderLabel.text = L.Tr("manager.older", string.Join("\n", e.OlderPaths));
        }

        void DeleteOlder()
        {
            var e = _entries.FirstOrDefault(x => x.Path == selectedPath);
            if (e == null || e.OlderPaths.Count == 0) return;
            if (!EditorUtility.DisplayDialog(L.Tr("confirm.title"), L.Tr("manager.deleteOlderConfirm", string.Join("\n", e.OlderPaths)), L.Tr("confirm.ok"), L.Tr("confirm.cancel")))
                return;
            foreach (var p in e.OlderPaths) AssetDatabase.DeleteAsset(p);
            RefreshList();
        }

        /// <summary>ディスク上のパッチをAssets/FBXPatches/へコピーして取り込む（外部仕様書5.2）。</summary>
        void ImportFromDisk()
        {
            var file = EditorUtility.OpenFilePanelWithFilters(L.Tr("manager.import"), "", new[] { "FBX Patch Manager", "fbxpatch,texpatch" });
            if (string.IsNullOrEmpty(file)) return;
            const string folder = "Assets/FBXPatches";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets", "FBXPatches");
            var destination = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{Path.GetFileName(file)}");
            File.Copy(file, FpmPaths.ToFull(destination));
            AssetDatabase.ImportAsset(destination);
            RefreshList();
            Select(destination, null);
        }
    }
}
