using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using UnityEditor.PackageManager;

namespace Syebun.FbxPatchManager.Tests
{
    public class LocalizationTests
    {
        static Dictionary<string, string> Load(string lang)
        {
            var info = PackageInfo.FindForAssembly(typeof(Localization.L).Assembly);
            var path = Path.Combine(info.resolvedPath, "Editor", "Localization", lang + ".json");
            return JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(path));
        }

        [Test]
        public void JapaneseAndEnglishHaveSameKeys()
        {
            var ja = Load("ja");
            var en = Load("en");
            CollectionAssert.IsEmpty(ja.Keys.Except(en.Keys), "only in ja");
            CollectionAssert.IsEmpty(en.Keys.Except(ja.Keys), "only in en");
        }

        [Test]
        public void EveryErrorAndWarningCodeHasText()
        {
            var en = Load("en");
            foreach (Core.FpmErrorCode code in System.Enum.GetValues(typeof(Core.FpmErrorCode)))
                Assert.IsTrue(en.ContainsKey("error." + code.ToString().Substring(0, 3)), code.ToString());
            foreach (Core.FpmWarningCode code in System.Enum.GetValues(typeof(Core.FpmWarningCode)))
                Assert.IsTrue(en.ContainsKey("warning." + code.ToString().Substring(0, 3)), code.ToString());
        }
    }
}
