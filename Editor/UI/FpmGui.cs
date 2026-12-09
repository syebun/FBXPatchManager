using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.UI
{
    /// <summary>
    /// IMGUIの画面で、文字やボタンが見切れず、横スクロールも出ないようにするための部品。
    /// 長い文字は折り返し、ボタンは文字に合わせた幅にする。
    /// </summary>
    public static class FpmGui
    {
        static GUIStyle _wrappedBold;
        static GUIStyle _wrappedLink;

        /// <summary>折り返す太字（見出しやパッチ名）。</summary>
        public static GUIStyle WrappedBold => _wrappedBold ?? (_wrappedBold = new GUIStyle(EditorStyles.boldLabel) { wordWrap = true });

        /// <summary>折り返すリンク（長いパス）。</summary>
        public static GUIStyle WrappedLink => _wrappedLink ?? (_wrappedLink = new GUIStyle(EditorStyles.linkLabel) { wordWrap = true });

        /// <summary>今の表示幅から、同じ行のほかの要素の分を引いた幅。横並びの中で折り返す文字の上限に使う。</summary>
        public static float AvailableWidth(float reserved = 0) => Mathf.Max(60, EditorGUIUtility.currentViewWidth - 40 - reserved);

        /// <summary>
        /// 開閉できる見出し。FoldoutHeaderGroupと違い、中にリスト（配列の欄）を置いても入れ子の警告が出ない。
        /// </summary>
        public static bool Section(bool open, string title)
        {
            EditorGUILayout.Space(2);
            return EditorGUILayout.Foldout(open, title, true, EditorStyles.foldoutHeader);
        }

        /// <summary>
        /// 指定の幅に収まるよう、文字に改行を入れる。IMGUIの折り返しは空白でしか切れず、
        /// 空白のない長いパスが右端で見切れるため、「/」「\」「_」「.」や空白の後ろでも切る。それでも長い部分は文字単位で切る。
        /// </summary>
        // 折り返しは文字の幅を何度も測るため重い。同じ文字・同じスタイル・同じ幅の結果を使い回す（再描画ごとに測らない）。
        static readonly Dictionary<(string text, GUIStyle style, int width), string> WrapCache = new Dictionary<(string, GUIStyle, int), string>();
        const int WrapCacheLimit = 2048;

        public static string Wrap(string text, GUIStyle style, float width)
        {
            if (string.IsNullOrEmpty(text) || width <= 0) return text;
            var key = (text, style, (int)width);
            if (WrapCache.TryGetValue(key, out var cached)) return cached;
            if (WrapCache.Count >= WrapCacheLimit) WrapCache.Clear();
            var wrapped = WrapUncached(text, style, width);
            WrapCache[key] = wrapped;
            return wrapped;
        }

        static string WrapUncached(string text, GUIStyle style, float width)
        {
            if (style.CalcSize(new GUIContent(text)).x <= width) return text;
            var result = new StringBuilder();
            foreach (var paragraph in text.Split('\n'))
            {
                if (result.Length > 0) result.Append('\n');
                var line = "";
                foreach (var token in Regex.Split(paragraph, @"(?<=[/\\ _.])"))
                {
                    if (token.Length == 0) continue;
                    if (line.Length > 0 && Width(style, line + token) > width)
                    {
                        result.Append(line).Append('\n');
                        line = "";
                    }
                    line += token;
                    // 1つの区切りだけで幅を超えるときは、文字単位で切る。
                    while (Width(style, line) > width && line.Length > 1)
                    {
                        var cut = line.Length - 1;
                        while (cut > 1 && Width(style, line.Substring(0, cut)) > width) cut--;
                        result.Append(line, 0, cut).Append('\n');
                        line = line.Substring(cut);
                    }
                }
                result.Append(line);
            }
            return result.ToString();
        }

        static float Width(GUIStyle style, string s) => style.CalcSize(new GUIContent(s)).x;

        /// <summary>チェックを左に置き、文字を折り返すトグル。文字をクリックしても切り替わる。</summary>
        /// <param name="reserved">同じ行のほかの要素（×ボタンなど）に使う幅。</param>
        public static bool Toggle(bool value, string text, float reserved = 0)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                value = EditorGUILayout.Toggle(value, GUILayout.Width(16));
                var width = AvailableWidth(16 + reserved);
                if (GUILayout.Button(Wrap(text, EditorStyles.wordWrappedLabel, width), EditorStyles.wordWrappedLabel, GUILayout.MaxWidth(width))) value = !value;
            }
            return value;
        }

        /// <summary>boolのプロパティを、文字が見切れないトグルで描く。</summary>
        public static void Toggle(SerializedProperty property, string text)
        {
            var value = Toggle(property.boolValue, text);
            if (value != property.boolValue) property.boolValue = value;
        }

        /// <summary>文字の長さに合わせた幅のボタン。</summary>
        public static bool Button(string text) => GUILayout.Button(text, GUILayout.ExpandWidth(false));

        /// <summary>「ラベル：値」の行。値が長ければ折り返す。</summary>
        public static void Info(string label, string value, GUIStyle style = null)
        {
            style = style ?? EditorStyles.wordWrappedMiniLabel;
            EditorGUILayout.LabelField(label, Wrap(value ?? "-", style, AvailableWidth(EditorGUIUtility.labelWidth)), style);
        }

        /// <summary>ラベルなしの、折り返す文字。</summary>
        public static void Text(string text, GUIStyle style = null)
        {
            style = style ?? EditorStyles.wordWrappedLabel;
            EditorGUILayout.LabelField(Wrap(text, style, AvailableWidth()), style);
        }
    }
}
