using System.Collections.Generic;
using System.IO;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Services;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.Settings
{
    /// <summary>個人設定（EditorPrefs）。</summary>
    public static class FpmSettings
    {
        const string Prefix = "jp.syebun.fbx-patch-manager.";

        /// <summary>"auto" / "ja" / "en"</summary>
        public static string Language
        {
            get => EditorPrefs.GetString(Prefix + "language", "auto");
            set
            {
                EditorPrefs.SetString(Prefix + "language", value);
                L.Reload();
            }
        }

        /// <summary>.fbxpatchの取り込み時に適用ウィザードを開くか。</summary>
        public static bool AutoOpenWizard
        {
            get => EditorPrefs.GetBool(Prefix + "autoOpenWizard", true);
            set => EditorPrefs.SetBool(Prefix + "autoOpenWizard", value);
        }

        /// <summary>上書きモードで適用前にバックアップを取るか（既定オン）。</summary>
        public static bool BackupByDefault
        {
            get => EditorPrefs.GetBool(Prefix + "backupByDefault", true);
            set => EditorPrefs.SetBool(Prefix + "backupByDefault", value);
        }

        /// <summary>生成Prefabで、VRChatのBlueprint IDを空にするか（既定オン）。</summary>
        public static bool ClearBlueprintId
        {
            get => EditorPrefs.GetBool(Prefix + "clearBlueprintId", true);
            set => EditorPrefs.SetBool(Prefix + "clearBlueprintId", value);
        }

        /// <summary>生成Prefabで、番号で持つブレンドシェイプの設定（瞼など）を名前で付け直すか（既定オン）。</summary>
        public static bool FixBlendShapeIndices
        {
            get => EditorPrefs.GetBool(Prefix + "fixBlendShapeIndices", true);
            set => EditorPrefs.SetBool(Prefix + "fixBlendShapeIndices", value);
        }

        /// <summary>（配布者）hdiffz.dllのパス。空ならプロジェクト内から探す。</summary>
        public static string HDiffzPath
        {
            get => EditorPrefs.GetString(Prefix + "hdiffzPath", "");
            set => EditorPrefs.SetString(Prefix + "hdiffzPath", value ?? "");
        }
    }

    /// <summary>プロジェクト設定（ProjectSettings/FBXPatchManager/Settings.json）。</summary>
    public static class FpmProjectSettings
    {
        [System.Serializable]
        sealed class Model
        {
            public string backupFolder = "FBXPatchBackups";
        }

        static Model _model;

        static string FilePath => Path.Combine(FpmPaths.ProjectRoot, "ProjectSettings", "FBXPatchManager", "Settings.json");

        static Model Current
        {
            get
            {
                if (_model != null) return _model;
                try
                {
                    _model = File.Exists(FilePath) ? JsonUtility.FromJson<Model>(File.ReadAllText(FilePath)) : null;
                }
                catch (System.Exception)
                {
                    _model = null;
                }
                return _model ?? (_model = new Model());
            }
        }

        /// <summary>バックアップ先（プロジェクト直下からの相対パス、または絶対パス）。</summary>
        public static string BackupFolder
        {
            get => string.IsNullOrWhiteSpace(Current.backupFolder) ? "FBXPatchBackups" : Current.backupFolder;
            set
            {
                Current.backupFolder = value;
                Save();
            }
        }

        static void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, JsonUtility.ToJson(Current, true));
        }
    }

    static class FpmSettingsProvider
    {
        static readonly string[] LanguageValues = { "auto", "ja", "en" };

        [SettingsProvider]
        static SettingsProvider Create()
        {
            return new SettingsProvider("Preferences/FBX Patch Manager", SettingsScope.User)
            {
                label = "FBX Patch Manager",
                guiHandler = _ =>
                {
                    var labels = new[] { L.Tr("settings.language.auto"), "日本語", "English" };
                    var index = System.Array.IndexOf(LanguageValues, FpmSettings.Language);
                    var next = EditorGUILayout.Popup(L.Tr("settings.language"), index < 0 ? 0 : index, labels);
                    if (next != index) FpmSettings.Language = LanguageValues[next];

                    FpmSettings.AutoOpenWizard = EditorGUILayout.Toggle(L.Tr("settings.autoOpen"), FpmSettings.AutoOpenWizard);
                    FpmSettings.BackupByDefault = EditorGUILayout.Toggle(L.Tr("settings.backup"), FpmSettings.BackupByDefault);

                    EditorGUILayout.Space();
                    EditorGUILayout.LabelField(L.Tr("settings.section.prefab"), EditorStyles.boldLabel);
                    FpmSettings.ClearBlueprintId = EditorGUILayout.Toggle(L.Tr("settings.clearBlueprintId"), FpmSettings.ClearBlueprintId);
                    FpmSettings.FixBlendShapeIndices = EditorGUILayout.Toggle(L.Tr("settings.fixBlendShapeIndices"), FpmSettings.FixBlendShapeIndices);

                    EditorGUILayout.Space();
                    EditorGUILayout.LabelField(L.Tr("settings.section.project"), EditorStyles.boldLabel);
                    var folder = EditorGUILayout.DelayedTextField(L.Tr("settings.backupFolder"), FpmProjectSettings.BackupFolder);
                    if (folder != FpmProjectSettings.BackupFolder) FpmProjectSettings.BackupFolder = folder;

                    EditorGUILayout.Space();
                    EditorGUILayout.LabelField(L.Tr("settings.section.creator"), EditorStyles.boldLabel);
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        FpmSettings.HDiffzPath = EditorGUILayout.DelayedTextField(L.Tr("settings.hdiffzPath"), FpmSettings.HDiffzPath);
                        if (GUILayout.Button(L.Tr("common.browse"), GUILayout.Width(80)))
                        {
                            var picked = EditorUtility.OpenFilePanel("hdiffz.dll", "", "dll");
                            if (!string.IsNullOrEmpty(picked)) FpmSettings.HDiffzPath = picked;
                        }
                    }

                    EditorGUILayout.Space();
                    if (GUILayout.Button(L.Tr("settings.clearHashCache"), GUILayout.Width(240)))
                        FpmServices.HashCache.Clear();
                },
                keywords = new HashSet<string>(new[] { "FBX", "Patch", "fbxpatch", "hdiffz", "VRChat" }),
            };
        }
    }
}
