using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.ProjectWindowCallback;
using UnityEngine;

namespace Syebun.FbxPatchManager.Creator.UI
{
    static class CreatorMenu
    {
        const string DefaultFileName = "NewPatchProject.asset";

        /// <summary>
        /// Projectウィンドウの右クリック（Create）から作る。その場で名前を付けられ、付けた名前を表示名（=パッチのID）にする。
        /// FBXを選んだ状態で作ると、そのFBXを元FBXとして登録する。
        /// </summary>
        [MenuItem("Assets/Create/FBX Patch Manager/Patch Project", priority = 300)]
        static void CreateFromProjectWindow()
        {
            var action = ScriptableObject.CreateInstance<CreateProjectAction>();
            action.Originals = SelectedModels();
            var icon = EditorGUIUtility.IconContent("ScriptableObject Icon").image as Texture2D;
            ProjectWindowUtil.StartNameEditingIfProjectWindowExists(0, action, DefaultFileName, icon, null);
        }

        [MenuItem("Tools/FBX Patch Manager/New Patch Project", priority = 200)]
        static void CreateFromToolsMenu()
        {
            var folder = "Assets";
            if (Selection.activeObject != null)
            {
                var path = AssetDatabase.GetAssetPath(Selection.activeObject);
                if (!string.IsNullOrEmpty(path)) folder = AssetDatabase.IsValidFolder(path) ? path : Path.GetDirectoryName(path)?.Replace('\\', '/');
            }
            var project = Create(AssetDatabase.GenerateUniqueAssetPath($"{folder}/{DefaultFileName}"), SelectedModels());
            Selection.activeObject = project;
            EditorGUIUtility.PingObject(project);
        }

        /// <summary>パッチプロジェクトを作って保存する。表示名はファイル名、originalsは元FBXとして登録する。</summary>
        internal static PatchProject Create(string assetPath, string[] originals)
        {
            var project = ScriptableObject.CreateInstance<PatchProject>();
            project.displayName = Path.GetFileNameWithoutExtension(assetPath);
            AssetDatabase.CreateAsset(project, assetPath);
            if (originals != null && originals.Length > 0) PatchProjectEditor.AddBases(project, originals);
            EditorUtility.SetDirty(project);
            AssetDatabase.SaveAssets();
            return project;
        }

        /// <summary>選択中のモデル（FBXなど）のパス。</summary>
        static string[] SelectedModels() => Selection.assetGUIDs
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p =>
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                return go != null && PrefabUtility.GetPrefabAssetType(go) == PrefabAssetType.Model;
            })
            .ToArray();

        /// <summary>名前の入力が終わったときに、その名前でパッチプロジェクトを作る。</summary>
        sealed class CreateProjectAction : EndNameEditAction
        {
            public string[] Originals;

            public override void Action(int instanceId, string pathName, string resourceFile)
            {
                var project = Create(AssetDatabase.GenerateUniqueAssetPath(pathName), Originals);
                ProjectWindowUtil.ShowCreatedAsset(project);
            }
        }
    }
}
