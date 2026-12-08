using System.Collections.Generic;
using System.Linq;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Prefabs;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.Creator.UI
{
    /// <summary>
    /// マテリアルスロットの差し替え1行の表示。レンダラー・スロット・マテリアル名は、ビルドする版の改変FBX
    /// （プロジェクト内にある場合）から▼で選べる。
    /// </summary>
    [CustomPropertyDrawer(typeof(MaterialSlotInfo))]
    public sealed class MaterialSlotInfoDrawer : PropertyDrawer
    {
        const float ButtonWidth = 22f;
        static float Line => EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) => Line * 4 + 4;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var renderer = property.FindPropertyRelative("rendererPath");
            var slot = property.FindPropertyRelative("slot");
            var source = property.FindPropertyRelative("sourceMaterial");
            var material = property.FindPropertyRelative("material");
            var fbx = ModifiedFbx(property);

            var r = new Rect(position.x, position.y + 2, position.width, EditorGUIUtility.singleLineHeight);
            using (new EditorGUI.PropertyScope(position, label, property))
            {
                WithMenu(r, renderer, L.Tr("creator.material.renderer"), fbx == null ? null : () => RendererMenu(fbx, renderer));
                r.y += Line;
                using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(renderer.stringValue)))
                {
                    var field = new Rect(r.x, r.y, r.width - ButtonWidth - 2, r.height);
                    slot.intValue = Mathf.Max(-1, EditorGUI.IntField(field, new GUIContent(L.Tr("creator.material.slot"), L.Tr("creator.material.slotHint")), slot.intValue));
                    var button = new Rect(r.xMax - ButtonWidth, r.y, ButtonWidth, r.height);
                    using (new EditorGUI.DisabledScope(fbx == null))
                        if (GUI.Button(button, "▼", EditorStyles.miniButton)) SlotMenu(fbx, renderer.stringValue, slot);
                }
                r.y += Line;
                WithMenu(r, source, L.Tr("creator.material.source"), fbx == null ? null : () => SourceMenu(fbx, renderer.stringValue, source));
                r.y += Line;
                EditorGUI.ObjectField(r, material, typeof(Material), new GUIContent(L.Tr("creator.material.material")));
            }
        }

        static void WithMenu(Rect r, SerializedProperty text, string label, System.Action menu)
        {
            var field = new Rect(r.x, r.y, r.width - ButtonWidth - 2, r.height);
            EditorGUI.PropertyField(field, text, new GUIContent(label));
            var button = new Rect(r.xMax - ButtonWidth, r.y, ButtonWidth, r.height);
            using (new EditorGUI.DisabledScope(menu == null))
                if (GUI.Button(button, "▼", EditorStyles.miniButton)) menu();
        }

        /// <summary>ビルドする版の改変FBX（プロジェクト内にあるときだけ）。</summary>
        static GameObject ModifiedFbx(SerializedProperty property)
        {
            if (!(property.serializedObject.targetObject is PatchProject project)) return null;
            var stored = project.BuildTarget()?.modifiedPath;
            if (!CreatorPaths.IsAssetPath(stored)) return null;
            return AssetDatabase.LoadAssetAtPath<GameObject>(stored);
        }

        static IEnumerable<Renderer> Renderers(GameObject fbx) => fbx.GetComponentsInChildren<Renderer>(true);

        static void RendererMenu(GameObject fbx, SerializedProperty target)
        {
            var menu = new GenericMenu();
            foreach (var r in Renderers(fbx))
            {
                var path = HierarchyPaths.Of(r.transform, fbx.transform);
                var count = r.sharedMaterials.Length;
                menu.AddItem(new GUIContent($"{Escape(path)} ({count})"), target.stringValue == path, SetText(target, path));
            }
            menu.ShowAsContext();
        }

        static void SlotMenu(GameObject fbx, string rendererPath, SerializedProperty target)
        {
            var renderer = Renderers(fbx).FirstOrDefault(r => HierarchyPaths.Of(r.transform, fbx.transform) == (rendererPath ?? "").Trim('/'));
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(L.Tr("creator.material.allSlots")), target.intValue < 0, Set(target, -1));
            if (renderer != null)
            {
                var materials = renderer.sharedMaterials;
                for (var i = 0; i < materials.Length; i++)
                {
                    var index = i;
                    menu.AddItem(new GUIContent($"{i}: {Escape(materials[i] != null ? materials[i].name : "None")}"), target.intValue == i, Set(target, index));
                }
            }
            menu.ShowAsContext();
        }

        static void SourceMenu(GameObject fbx, string rendererPath, SerializedProperty target)
        {
            var renderers = Renderers(fbx);
            if (!string.IsNullOrWhiteSpace(rendererPath))
                renderers = renderers.Where(r => HierarchyPaths.Of(r.transform, fbx.transform) == rendererPath.Trim('/'));
            var names = renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null).Select(m => m.name).Distinct().OrderBy(n => n);
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(L.Tr("creator.material.anyName")), string.IsNullOrEmpty(target.stringValue), SetText(target, ""));
            foreach (var n in names)
            {
                var name = n;
                menu.AddItem(new GUIContent(Escape(name)), target.stringValue == name, SetText(target, name));
            }
            menu.ShowAsContext();
        }

        // メニューはOnGUIの後で呼ばれるため、SerializedPropertyではなくSerializedObjectとパスを持っておく。
        static GenericMenu.MenuFunction Set(SerializedProperty p, int value) => Assign(p, x => x.intValue = value);

        static GenericMenu.MenuFunction SetText(SerializedProperty p, string value) => Assign(p, x => x.stringValue = value);

        static GenericMenu.MenuFunction Assign(SerializedProperty p, System.Action<SerializedProperty> set)
        {
            var so = p.serializedObject;
            var path = p.propertyPath;
            return () =>
            {
                if (so.targetObject == null) return;
                so.Update();
                var target = so.FindProperty(path);
                if (target == null) return;
                set(target);
                so.ApplyModifiedProperties();
            };
        }

        /// <summary>メニューで「/」が階層に、「&amp;」などがショートカットに解釈されないようにする。</summary>
        static string Escape(string s) => (s ?? "").Replace("/", "∕").Replace("&", "＆").Replace("%", "％").Replace("#", "＃");
    }
}
