using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.UI;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.Importing
{
    /// <summary>Projectウィンドウでパッチ（.fbxpatch・.texpatch）を選んだときのInspector。</summary>
    [CustomEditor(typeof(FbxPatchAsset), true)]
    public sealed class FbxPatchAssetEditor : UnityEditor.Editor
    {
        Vector2 _readmeScroll;

        public override void OnInspectorGUI()
        {
            var asset = (FbxPatchAsset)target;
            if (!asset.IsValid)
            {
                EditorGUILayout.HelpBox(L.Tr("error." + asset.ErrorCode) + "\n" + asset.ErrorDetail, MessageType.Error);
                return;
            }

            EditorGUILayout.LabelField(asset.DisplayName, FpmGui.WrappedBold);
            FpmGui.Info(L.Tr("inspector.version"), asset.Version, EditorStyles.wordWrappedLabel);
            FpmGui.Info(L.Tr("inspector.author"), asset.Author, EditorStyles.wordWrappedLabel);
            FpmGui.Info("ID", asset.PatchId, EditorStyles.wordWrappedLabel);

            var manifest = asset.Manifest;
            if (manifest?.Target != null)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField(L.Tr("inspector.bases"), EditorStyles.boldLabel);
                foreach (var b in manifest.Target.Bases)
                    EditorGUILayout.LabelField("・" + b.Label, EditorStyles.wordWrappedLabel);
            }

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(manifest == null))
            {
                if (GUILayout.Button(L.Tr("inspector.openWizard"), GUILayout.Height(28)))
                    PatchManagerWindow.Open(AssetDatabase.GetAssetPath(asset));
            }

            var readmeUrl = PatchReadme.Url(asset);
            if (readmeUrl != null)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField(L.Tr("manager.readmeWeb"), EditorStyles.boldLabel);
                if (GUILayout.Button(FpmGui.Wrap(readmeUrl, FpmGui.WrappedLink, FpmGui.AvailableWidth()), FpmGui.WrappedLink))
                    PatchReadme.OpenUrl(asset);
                EditorGUIUtility.AddCursorRect(GUILayoutUtility.GetLastRect(), MouseCursor.Link);
            }

            if (!string.IsNullOrEmpty(asset.Readme))
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("README", EditorStyles.boldLabel);
                _readmeScroll = EditorGUILayout.BeginScrollView(_readmeScroll, GUILayout.MaxHeight(240));
                EditorGUILayout.TextArea(asset.Readme, EditorStyles.wordWrappedLabel);
                EditorGUILayout.EndScrollView();
            }
        }
    }
}
