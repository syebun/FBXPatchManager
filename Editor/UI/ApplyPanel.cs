using System;
using System.Collections.Generic;
using System.Linq;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Core.State;
using Syebun.FbxPatchManager.Importing;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Prefabs;
using Syebun.FbxPatchManager.Services;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Syebun.FbxPatchManager.UI
{
    /// <summary>
    /// 1つのパッチの適用画面（外部仕様書10.1）。パッチ管理ウィンドウの右側に表示する。
    /// 検出結果・出力・Prefab生成を並べ、既定値を埋めた状態で表示する。操作は「適用」と確認ダイアログの2クリックで完了する。
    /// </summary>
    public sealed class ApplyPanel : VisualElement
    {
        string patchPath;
        string pendingManualSource;

        ApplyWizardModel _model;

        /// <summary>適用・元に戻す・Prefab生成で、プロジェクトの状態が変わったとき。</summary>
        public event Action Changed;

        /// <summary>表示中のパッチのパス。</summary>
        public string PatchPath => patchPath;

        Button _readme;
        Button _readmeWeb;
        Label _readmeUrl;

        Label _title;
        Label _subtitle;
        HelpBox _stateBox;
        Label _sourceLabel;
        ObjectField _manualField;
        RadioButtonGroup _mode;
        Toggle _backup;
        VisualElement _separateBox;
        TextField _folder;
        TextField _fileName;
        VisualElement _prefabSection;
        Label _prefabNote;
        Toggle _generatePrefabs;
        Toggle _assignMaterials;
        VisualElement _prefabList;
        VisualElement _prefabOptions;
        DropdownField _matching;
        Toggle _keepChain;
        Toggle _clearBlueprint;
        Button _prefabsOnly;
        Button _apply;
        Button _revert;
        HelpBox _result;

        static readonly string[] ModeValues = { ApplyModes.Overwrite, ApplyModes.Separate };

        public ApplyPanel()
        {
            style.flexGrow = 1;
            Build();
        }

        /// <summary>パッチを表示する。manualSourcePathを渡すと、そのファイルを適用元として照合した状態にする。</summary>
        public void Load(string patchAssetPath, string manualSourcePath = null)
        {
            patchPath = patchAssetPath;
            pendingManualSource = manualSourcePath;
            if (_manualField != null) _manualField.SetValueWithoutNotify(null);
            Reload();
        }

        void Build()
        {
            var root = this;
            root.Clear();
            // 横スクロールは出さない。中身は幅に合わせて折り返す・縮める。
            var scroll = new ScrollView(ScrollViewMode.Vertical) { style = { flexGrow = 1 }, horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            var body = scroll.contentContainer;
            body.style.paddingLeft = body.style.paddingRight = 12;
            body.style.paddingTop = 10;
            root.Add(scroll);

            _title = new Label { style = { unityFontStyleAndWeight = FontStyle.Bold, fontSize = 15 } };
            _subtitle = new Label { style = { color = new Color(0.6f, 0.6f, 0.6f), marginBottom = 6, whiteSpace = WhiteSpace.Normal } };
            var titleRow = Row();
            _title.style.flexGrow = 1;
            _title.style.flexShrink = 1;
            _title.style.whiteSpace = WhiteSpace.Normal;
            titleRow.Add(_title);
            _readme = new Button(() => { if (_model?.Asset != null) PatchReadme.OpenFile(_model.Asset); }) { text = "README" };
            titleRow.Add(Fixed(_readme));
            // WebのREADME。同梱のREADMEと両方あれば両方のボタンを出す。
            _readmeWeb = new Button(() => { if (_model?.Asset != null) PatchReadme.OpenUrl(_model.Asset); }) { text = L.Tr("manager.readmeWeb") };
            titleRow.Add(Fixed(_readmeWeb));
            titleRow.Add(Fixed(new Button(() => { if (_model?.Asset != null) EditorGUIUtility.PingObject(_model.Asset); }) { text = L.Tr("manager.ping") }));
            body.Add(titleRow);
            body.Add(_subtitle);
            // 飛び先が分かるよう、WebのREADMEのURLを表示する（クリックでも開く）。
            _readmeUrl = new Label { style = { whiteSpace = WhiteSpace.Normal, marginTop = -4, marginBottom = 6, color = new Color(0.35f, 0.6f, 1f) } };
            _readmeUrl.RegisterCallback<ClickEvent>(_ => { if (_model?.Asset != null) PatchReadme.OpenUrl(_model.Asset); });
            body.Add(_readmeUrl);

            // 1. 検出結果
            body.Add(Section(L.Tr("wizard.section.detect")));
            _stateBox = new HelpBox("", HelpBoxMessageType.Info);
            body.Add(_stateBox);
            _sourceLabel = new Label { style = { whiteSpace = WhiteSpace.Normal, marginTop = 2, marginBottom = 4 } };
            body.Add(_sourceLabel);
            var manualRow = new VisualElement();
            _manualField = new ObjectField(L.Tr("wizard.manual")) { objectType = typeof(UnityEngine.Object), allowSceneObjects = false, style = { flexGrow = 1 } };
            Shrinkable(_manualField);
            // ファイルを指定したら、その場で照合する。外したら自動の検出に戻す。
            _manualField.RegisterValueChangedCallback(e =>
            {
                if (e.newValue != null) OnManualCheck();
                else if (e.previousValue != null) OnRedetect();
            });
            manualRow.Add(_manualField);
            var manualButtons = Row();
            manualButtons.style.justifyContent = Justify.FlexEnd;
            manualButtons.Add(Fixed(new Button(OnRedetect) { text = L.Tr("wizard.redetect") }));
            manualRow.Add(manualButtons);
            body.Add(manualRow);

            // 2. 出力
            body.Add(Section(L.Tr("wizard.section.output")));
            _mode = new RadioButtonGroup(L.Tr("wizard.mode"), new List<string> { L.Tr("wizard.mode.overwrite"), L.Tr("wizard.mode.separate") });
            _mode.RegisterValueChangedCallback(e =>
            {
                if (_model == null || e.newValue < 0) return;
                _model.ChooseMode(ModeValues[e.newValue]);
                // 上書きと別ファイル出力で、候補を探す元ファイルが違うことがあるため探し直す。
                _model.LoadPrefabCandidates();
                RefreshView();
            });
            body.Add(_mode);
            _backup = new Toggle(L.Tr("wizard.backup"));
            _backup.RegisterValueChangedCallback(e => { if (_model != null) _model.Backup = e.newValue; });
            body.Add(_backup);
            _separateBox = new VisualElement();
            var folderRow = Row();
            _folder = new TextField(L.Tr("wizard.folder")) { style = { flexGrow = 1 } };
            _folder.RegisterValueChangedCallback(e => _model?.ChooseOutput(e.newValue, null));
            folderRow.Add(Shrinkable(_folder));
            folderRow.Add(Fixed(new Button(OnBrowseFolder) { text = L.Tr("wizard.browse") }));
            _separateBox.Add(folderRow);
            _fileName = new TextField(L.Tr("wizard.fileName"));
            _fileName.RegisterValueChangedCallback(e => _model?.ChooseOutput(null, e.newValue));
            _separateBox.Add(_fileName);
            body.Add(_separateBox);

            // 3. Prefab生成
            _prefabSection = new VisualElement();
            _prefabSection.Add(Section(L.Tr("wizard.section.prefab")));
            _prefabNote = new Label { style = { color = new Color(0.6f, 0.6f, 0.6f), whiteSpace = WhiteSpace.Normal } };
            _prefabSection.Add(_prefabNote);
            _generatePrefabs = new Toggle(L.Tr("wizard.prefab.generate"));
            _generatePrefabs.RegisterValueChangedCallback(e =>
            {
                if (_model == null) return;
                _model.GeneratePrefabs = e.newValue;
                RefreshView();
            });
            _prefabSection.Add(_generatePrefabs);
            _assignMaterials = new Toggle(L.Tr("wizard.prefab.assignMaterials"));
            _assignMaterials.RegisterValueChangedCallback(e =>
            {
                if (_model == null) return;
                _model.AssignMaterialsOnOverwrite = e.newValue;
                RefreshView();
            });
            _prefabSection.Add(_assignMaterials);
            _prefabList = new VisualElement { style = { marginLeft = 16 } };
            _prefabSection.Add(_prefabList);
            _prefabOptions = new VisualElement { style = { marginLeft = 16 } };
            var addField = new ObjectField(L.Tr("wizard.prefab.add")) { objectType = typeof(GameObject), allowSceneObjects = false };
            addField.RegisterValueChangedCallback(e =>
            {
                if (_model == null || e.newValue == null) return;
                var path = AssetDatabase.GetAssetPath(e.newValue);
                if (!_model.AddPrefabCandidate(path)) ShowResult(L.Tr("wizard.prefab.unrelated", path), HelpBoxMessageType.Warning);
                addField.SetValueWithoutNotify(null);
                RefreshView();
            });
            _prefabOptions.Add(addField);
            _matching = new DropdownField(L.Tr("wizard.prefab.matching"),
                new List<string> { L.Tr("wizard.prefab.byHierarchy"), L.Tr("wizard.prefab.byName") }, 0);
            _matching.RegisterValueChangedCallback(e =>
            {
                if (_model != null) _model.Matching = _matching.index == 1 ? ObjectMatching.ByName : ObjectMatching.ByHierarchy;
            });
            _prefabOptions.Add(_matching);
            _keepChain = new Toggle(L.Tr("wizard.prefab.keepChain"));
            _keepChain.RegisterValueChangedCallback(e => { if (_model != null) _model.KeepVariantChain = e.newValue; });
            _prefabOptions.Add(_keepChain);
            _clearBlueprint = new Toggle(L.Tr("wizard.prefab.clearBlueprint"));
            _clearBlueprint.RegisterValueChangedCallback(e => { if (_model != null) _model.ClearBlueprintId = e.newValue; });
            _prefabOptions.Add(_clearBlueprint);
            _prefabsOnly = new Button(OnPrefabsOnly) { text = L.Tr("wizard.prefab.only"), style = { alignSelf = Align.FlexStart, marginTop = 4 } };
            _prefabOptions.Add(_prefabsOnly);
            _prefabSection.Add(_prefabOptions);
            body.Add(_prefabSection);

            // 結果とボタン
            var footer = new VisualElement { style = { paddingLeft = 12, paddingRight = 12, paddingBottom = 10 } };
            _result = new HelpBox("", HelpBoxMessageType.Info) { style = { display = DisplayStyle.None } };
            footer.Add(_result);
            var buttons = Row();
            buttons.style.justifyContent = Justify.FlexEnd;
            buttons.style.marginTop = 8;
            _revert = new Button(OnRevert) { text = L.Tr("wizard.revert") };
            _apply = new Button(OnApply) { text = L.Tr("wizard.apply"), style = { unityFontStyleAndWeight = FontStyle.Bold, minWidth = 110, height = 26 } };
            buttons.Add(_revert);
            buttons.Add(_apply);
            footer.Add(buttons);
            root.Add(footer);
        }

        /// <summary>表示中のパッチを読み直して検出し直す。</summary>
        public void Reload()
        {
            if (_title == null) return;
            if (string.IsNullOrEmpty(patchPath))
            {
                _model = null;
                ShowEmpty();
                return;
            }
            _model = ApplyWizardModel.Load(patchPath);
            HideResult();
            if (_model.Manifest == null)
            {
                RefreshView();
                return;
            }
            try
            {
                EditorUtility.DisplayProgressBar(L.Tr("progress.title"), L.Tr("progress.detect"), 0.3f);
                _model.Detect();
                if (!string.IsNullOrEmpty(pendingManualSource))
                {
                    var manual = pendingManualSource;
                    pendingManualSource = null;
                    _model.SetManualSource(manual);
                    _manualField.SetValueWithoutNotify(AssetDatabase.LoadMainAssetAtPath(manual));
                }
                EditorUtility.DisplayProgressBar(L.Tr("progress.title"), L.Tr("progress.prefabs"), 0.7f);
                _model.LoadPrefabCandidates();
            }
            catch (FpmException e)
            {
                ShowResult(ErrorMessage(e), HelpBoxMessageType.Error);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            RefreshView();
        }

        void ShowEmpty()
        {
            _title.text = L.Tr("manager.selectPatch");
            _subtitle.text = "";
            _stateBox.text = L.Tr("manager.selectPatchHint");
            _stateBox.messageType = HelpBoxMessageType.Info;
            _sourceLabel.text = "";
            ShowReadme(null);
            _apply.SetEnabled(false);
            _revert.SetEnabled(false);
            _prefabSection.style.display = DisplayStyle.None;
            HideResult();
        }

        /// <summary>同梱のREADMEとWebのREADMEのボタンを、あるものだけ出す。どちらもなければ同梱のボタンを押せない状態で出す。</summary>
        void ShowReadme(FbxPatchAsset asset)
        {
            var hasFile = PatchReadme.HasFile(asset);
            var url = PatchReadme.Url(asset);
            _readme.style.display = hasFile || url == null ? DisplayStyle.Flex : DisplayStyle.None;
            _readme.SetEnabled(hasFile);
            _readmeWeb.style.display = url != null ? DisplayStyle.Flex : DisplayStyle.None;
            _readmeWeb.tooltip = url ?? "";
            _readmeUrl.style.display = url != null ? DisplayStyle.Flex : DisplayStyle.None;
            _readmeUrl.text = url != null ? L.Tr("manager.readmeUrl", url) : "";
            _readmeUrl.tooltip = url ?? "";
        }

        void RefreshView()
        {
            if (_model == null) return;
            ShowReadme(_model.Asset);
            var manifest = _model.Manifest;
            if (manifest == null)
            {
                var asset = _model.Asset;
                _title.text = asset != null ? asset.name : patchPath;
                _subtitle.text = "";
                _stateBox.text = asset != null ? L.Tr("error." + asset.ErrorCode) + "\n" + asset.ErrorDetail : L.Tr("wizard.notLoaded");
                _stateBox.messageType = HelpBoxMessageType.Error;
                _apply.SetEnabled(false);
                _revert.SetEnabled(false);
                _prefabSection.style.display = DisplayStyle.None;
                return;
            }

            _title.text = $"{manifest.DisplayName}  {PatchVersions.Display(manifest.Version)}";
            _subtitle.text = L.Tr("wizard.subtitle", manifest.Author ?? "-", string.Join(" / ", _model.Target.Bases.Select(b => b.Label)));

            UpdateStateBox();

            var source = _model.Source;
            _sourceLabel.text = source != null ? L.Tr("wizard.source", source.Base?.Label ?? source.HistoryVersion, source.File.AssetPath) : "";

            _mode.SetValueWithoutNotify(Array.IndexOf(ModeValues, _model.Mode));
            _backup.SetValueWithoutNotify(_model.Backup);
            _backup.style.display = _model.Mode == ApplyModes.Overwrite ? DisplayStyle.Flex : DisplayStyle.None;
            _separateBox.style.display = _model.Mode == ApplyModes.Separate ? DisplayStyle.Flex : DisplayStyle.None;
            _folder.SetValueWithoutNotify(_model.OutputFolder);
            _fileName.SetValueWithoutNotify(_model.OutputFileName);

            RefreshPrefabSection();

            _apply.SetEnabled(_model.CanApply);
            _revert.SetEnabled(_model.CanRevert);
        }

        void RefreshPrefabSection()
        {
            if (!_model.SupportsPrefabs)
            {
                _prefabSection.style.display = DisplayStyle.None;
                return;
            }
            _prefabSection.style.display = DisplayStyle.Flex;
            var separate = _model.Mode == ApplyModes.Separate;
            // 上書きでは生成しないが、配布者がマテリアルの差し替えを指定していれば、元のPrefabのマテリアルだけ差し替えられる。
            var overwriteMaterials = !separate && _model.HasMaterialMap;
            _prefabNote.text = separate
                ? (_model.PrefabCandidates.Count == 0 ? L.Tr("wizard.prefab.none") : L.Tr("wizard.prefab.hint"))
                : overwriteMaterials
                    ? (_model.PrefabCandidates.Count == 0 ? L.Tr("wizard.prefab.none") : L.Tr("wizard.prefab.overwriteMaterialNote"))
                    : L.Tr("wizard.prefab.overwriteNote");
            _generatePrefabs.style.display = separate ? DisplayStyle.Flex : DisplayStyle.None;
            _generatePrefabs.SetValueWithoutNotify(_model.GeneratePrefabs);
            _assignMaterials.style.display = overwriteMaterials ? DisplayStyle.Flex : DisplayStyle.None;
            _assignMaterials.SetValueWithoutNotify(_model.AssignMaterialsOnOverwrite);
            var showMaterialList = overwriteMaterials && _model.AssignMaterialsOnOverwrite;
            var showList = separate && _model.GeneratePrefabs || _model.CanGeneratePrefabsOnly || showMaterialList;
            _prefabList.style.display = showList ? DisplayStyle.Flex : DisplayStyle.None;
            _prefabOptions.style.display = showList ? DisplayStyle.Flex : DisplayStyle.None;
            // 生成の設定は、上書きのマテリアル差し替えでは使わない。
            var generation = separate ? DisplayStyle.Flex : DisplayStyle.None;
            _matching.style.display = generation;
            _keepChain.style.display = generation;
            _clearBlueprint.style.display = generation;

            _prefabList.Clear();
            foreach (var candidate in _model.PrefabCandidates)
            {
                var c = candidate;
                // チェックを左に置き、長いパスは折り返す（見切れや横スクロールを出さないため）。
                var toggle = new Toggle
                {
                    text = $"{c.Path}  ({L.Tr("prefabKind." + c.Kind)}{(c.IsDefault ? ", " + L.Tr("wizard.prefab.default") : "")})",
                    value = c.Selected,
                    style = { flexShrink = 1, minWidth = 0 },
                };
                var text = toggle.Q<Label>(className: Toggle.textUssClassName);
                if (text != null)
                {
                    text.style.whiteSpace = WhiteSpace.Normal;
                    text.style.flexShrink = 1;
                }
                toggle.RegisterValueChangedCallback(e => c.Selected = e.newValue);
                _prefabList.Add(toggle);
            }
            _matching.SetValueWithoutNotify(_model.Matching == ObjectMatching.ByName ? _matching.choices[1] : _matching.choices[0]);
            _keepChain.SetValueWithoutNotify(_model.KeepVariantChain);
            _clearBlueprint.SetValueWithoutNotify(_model.ClearBlueprintId);
            _prefabsOnly.style.display = _model.CanGeneratePrefabsOnly ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void UpdateStateBox()
        {
            var status = _model.Status;
            if (status == null)
            {
                _stateBox.text = L.Tr("wizard.notDetected");
                _stateBox.messageType = HelpBoxMessageType.Info;
                return;
            }
            _stateBox.text = StateText(_model);
            _stateBox.messageType = status.State == TargetState.NoBase ? HelpBoxMessageType.Error
                : status.State == TargetState.UnknownContent ? HelpBoxMessageType.Warning
                : HelpBoxMessageType.Info;
        }

        /// <summary>状態の説明文（パッチ一覧でも使う）。</summary>
        public static string StateText(ApplyWizardModel model)
        {
            var status = model.Status;
            if (status == null) return L.Tr("wizard.notDetected");
            switch (status.State)
            {
                case TargetState.Applicable:
                    return L.Tr("state.applicable");
                case TargetState.Applied:
                    return L.Tr("state.applied", status.Applied.File.AssetPath);
                case TargetState.UpdateAvailable:
                    return L.Tr("state.update", PatchVersions.Display(status.Outdated.HistoryVersion), PatchVersions.Display(model.Manifest.Version), status.Outdated.File.AssetPath);
                case TargetState.UnknownContent:
                    return L.Tr("state.unknown", status.UnknownContentPath);
                default:
                    var products = model.Manifest.RequiredProducts?.Select(p => $"{p.Name} ({string.Join(", ", p.Versions)}) {p.Url}") ?? Enumerable.Empty<string>();
                    return L.Tr("state.noBase", string.Join("\n", products));
            }
        }

        void OnApply()
        {
            if (_model == null || !_model.CanApply) return;
            var request = _model.BuildRequest();
            var output = request.Mode == ApplyModes.Overwrite
                ? request.Source.File.AssetPath
                : $"{request.OutputFolder}/{request.OutputFileName}";
            var message = request.Mode == ApplyModes.Overwrite
                ? L.Tr("confirm.overwrite", request.Source.File.AssetPath, request.Backup ? L.Tr("confirm.backupOn") : L.Tr("confirm.backupOff"))
                : L.Tr("confirm.separate", request.Source.File.AssetPath, output);
            if (_model.WillGeneratePrefabs)
                message += "\n\n" + L.Tr("confirm.prefabs", _model.PrefabCandidates.Count(c => c.Selected));
            if (request.Mode == ApplyModes.Overwrite && _model.WillAssignMaterials)
                message += "\n\n" + L.Tr("confirm.assignMaterials", _model.PrefabCandidates.Count(c => c.Selected));
            if (_model.Status?.State == TargetState.UnknownContent && request.Mode == ApplyModes.Overwrite)
                message += "\n\n" + L.Tr("warning.W02");
            if (!EditorUtility.DisplayDialog(L.Tr("confirm.title"), message, L.Tr("confirm.ok"), L.Tr("confirm.cancel")))
                return;

            try
            {
                var content = _model.Apply();
                Reload();
                Changed?.Invoke();
                ShowResult(string.Join("\n", content.Lines), content.Warnings.Count > 0 || content.Reports.Any(r => r.Warnings.Count > 0 || !r.Succeeded)
                    ? HelpBoxMessageType.Warning : HelpBoxMessageType.Info);
                ResultWindow.Show(content);
            }
            catch (OperationCanceledException)
            {
                ShowResult(L.Tr("result.canceled"), HelpBoxMessageType.Warning);
            }
            catch (FpmException e)
            {
                ShowResult(ErrorMessage(e), HelpBoxMessageType.Error);
            }
        }

        void OnPrefabsOnly()
        {
            _model?.RefreshRecord();
            if (_model == null || !_model.CanGeneratePrefabsOnly) return;
            if (!_model.PrefabCandidates.Any(c => c.Selected))
            {
                ShowResult(L.Tr("wizard.prefab.noneSelected"), HelpBoxMessageType.Warning);
                return;
            }
            if (!EditorUtility.DisplayDialog(L.Tr("confirm.title"), L.Tr("confirm.prefabsOnly", _model.Record.OutputPath,
                    _model.PrefabCandidates.Count(c => c.Selected)), L.Tr("confirm.ok"), L.Tr("confirm.cancel")))
                return;
            try
            {
                var content = _model.GeneratePrefabsOnly();
                Reload();
                Changed?.Invoke();
                ResultWindow.Show(content);
            }
            catch (FpmException e)
            {
                ShowResult(ErrorMessage(e), HelpBoxMessageType.Error);
            }
        }

        void OnRevert()
        {
            // 最新の記録で確認・削除する（ほかの画面で生成したPrefabも一緒に消すため）。
            _model?.RefreshRecord();
            var record = _model?.Record;
            if (record == null) return;
            if (!ConfirmRevert(record)) return;
            try
            {
                var skipped = FpmServices.CreateApplyService().Revert(record);
                Reload();
                Changed?.Invoke();
                if (skipped.Count > 0)
                    ShowResult(L.Tr("result.reverted", record.OutputPath) + "\n" + L.Tr("result.revertSkipped", string.Join("\n", skipped)), HelpBoxMessageType.Warning);
                else
                    ShowResult(L.Tr("result.reverted", record.OutputPath), HelpBoxMessageType.Info);
            }
            catch (FpmException e)
            {
                ShowResult(ErrorMessage(e), HelpBoxMessageType.Error);
            }
        }

        /// <summary>元に戻す前の確認。</summary>
        public static bool ConfirmRevert(Core.Records.ApplyRecord record)
        {
            var message = record.Mode == ApplyModes.Overwrite
                ? L.Tr("confirm.revertOverwrite", record.OutputPath, record.BackupPath)
                : L.Tr("confirm.revertSeparate", string.Join("\n", new[] { record.OutputPath }.Concat(record.GeneratedPrefabPaths)));
            if (record.Mode == ApplyModes.Overwrite && record.MaterialPrefabs != null && record.MaterialPrefabs.Count > 0)
                message += "\n\n" + L.Tr("confirm.revertMaterialPrefabs", string.Join("\n", record.MaterialPrefabs.Select(p => p.Path)));
            return EditorUtility.DisplayDialog(L.Tr("confirm.title"), message, L.Tr("confirm.ok"), L.Tr("confirm.cancel"));
        }

        /// <summary>手動で指定したファイルを適用元として照合する（ファイルを指定したときに呼ばれる）。</summary>
        void OnManualCheck()
        {
            if (_model?.Manifest == null || _manualField.value == null) return;
            try
            {
                _model.SetManualSource(AssetDatabase.GetAssetPath(_manualField.value));
                _model.LoadPrefabCandidates();
                HideResult();
            }
            catch (FpmException e)
            {
                _model.ClearManualSource();
                ShowResult(ErrorMessage(e), HelpBoxMessageType.Error);
            }
            RefreshView();
        }

        void OnRedetect()
        {
            _manualField.SetValueWithoutNotify(null);
            Reload();
        }

        void OnBrowseFolder()
        {
            var selected = EditorUtility.OpenFolderPanel(L.Tr("wizard.folder"), _model?.OutputFolder ?? "Assets", "");
            if (string.IsNullOrEmpty(selected)) return;
            var relative = FpmPaths.ToProjectRelative(selected);
            if (!relative.StartsWith("Assets", StringComparison.Ordinal))
            {
                ShowResult(L.Tr("wizard.folderMustBeAssets"), HelpBoxMessageType.Warning);
                return;
            }
            _model.ChooseOutput(relative, null);
            RefreshView();
        }

        static string ErrorMessage(FpmException e) => $"{e.ShortCode}: {L.Tr("error." + e.ShortCode)}\n{e.Detail}";

        void ShowResult(string text, HelpBoxMessageType type)
        {
            _result.text = text;
            _result.messageType = type;
            _result.style.display = DisplayStyle.Flex;
        }

        void HideResult()
        {
            if (_result != null) _result.style.display = DisplayStyle.None;
        }

        static Label Section(string text) => new Label(text)
        {
            style = { unityFontStyleAndWeight = FontStyle.Bold, marginTop = 10, marginBottom = 4, fontSize = 13 }
        };

        /// <summary>幅が足りないときに縮む入力欄にする。</summary>
        static T Shrinkable<T>(T field) where T : VisualElement
        {
            field.style.flexGrow = 1;
            field.style.flexShrink = 1;
            field.style.minWidth = 0;
            return field;
        }

        /// <summary>縮まないボタンにする（文字が見切れないように）。</summary>
        static T Fixed<T>(T element) where T : VisualElement
        {
            element.style.flexShrink = 0;
            return element;
        }

        static VisualElement Row() => new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };
    }
}
