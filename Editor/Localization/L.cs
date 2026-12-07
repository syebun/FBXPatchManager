using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Syebun.FbxPatchManager.Settings;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.Localization
{
    /// <summary>
    /// UI文言の辞書。Editor/Localization/{言語}.json からキーで引く。
    /// 見つからないキーは、英語の辞書、キーそのものの順で代わりに返す。
    /// </summary>
    public static class L
    {
        static Dictionary<string, string> _current;
        static Dictionary<string, string> _fallback;
        static string _loadedLanguage;

        public static string Language
        {
            get
            {
                var setting = FpmSettings.Language;
                if (setting == "ja" || setting == "en") return setting;
                return Application.systemLanguage == SystemLanguage.Japanese ? "ja" : "en";
            }
        }

        public static string Tr(string key)
        {
            EnsureLoaded();
            if (_current != null && _current.TryGetValue(key, out var v)) return v;
            if (_fallback != null && _fallback.TryGetValue(key, out v)) return v;
            return key;
        }

        public static string Tr(string key, params object[] args)
        {
            var format = Tr(key);
            try
            {
                return string.Format(format, args);
            }
            catch (System.FormatException)
            {
                return format;
            }
        }

        public static void Reload() => _loadedLanguage = null;

        static void EnsureLoaded()
        {
            var lang = Language;
            if (_loadedLanguage == lang) return;
            _current = Load(lang);
            _fallback = lang == "en" ? _current : Load("en");
            _loadedLanguage = lang;
        }

        static Dictionary<string, string> Load(string lang)
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(L).Assembly);
            var root = info != null ? info.resolvedPath : Path.Combine("Packages", Services.FpmPaths.PackageName);
            var path = Path.Combine(root, "Editor", "Localization", lang + ".json");
            if (!File.Exists(path)) return null;
            try
            {
                return JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(path));
            }
            catch (JsonException e)
            {
                Debug.LogWarning("[FPM] localization file is broken: " + path + " " + e.Message);
                return null;
            }
        }
    }
}
