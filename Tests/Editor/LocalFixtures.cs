using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Syebun.FbxPatchManager.Core.HPatch;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>
    /// 配布できない実データ（市販FBXと差分）の置き場所。UserSettings/FBXPatchManager/LocalFixtures.json に書く。
    /// old に "@case:名前" と書くと、そのケースの出力をベースにする（v2.0→v2.1のような更新用差分のため）。
    /// </summary>
    public static class LocalFixtures
    {
        public const string FixtureFile = "UserSettings/FBXPatchManager/LocalFixtures.json";
        const string CasePrefix = "@case:";

        public sealed class FixtureCase
        {
            [JsonProperty("name")] public string Name;
            [JsonProperty("old")] public string Old;
            [JsonProperty("diff")] public string Diff;
            [JsonProperty("expectedSha256")] public string ExpectedSha256;
            public override string ToString() => Name;
        }

        /// <summary>Prefab生成の結合テストに使う元FBXと、出力FBXを作るケース。</summary>
        public sealed class PrefabFixture
        {
            [JsonProperty("original")] public string Original;
            [JsonProperty("outputCase")] public string OutputCase;
        }

        sealed class Model
        {
            [JsonProperty("cases")] public List<FixtureCase> Cases = new List<FixtureCase>();
            [JsonProperty("prefab")] public PrefabFixture Prefab;
        }

        static Model _model;
        static readonly Dictionary<string, string> Outputs = new Dictionary<string, string>();

        public static bool Exists => File.Exists(FixtureFile);

        static Model Load()
        {
            if (_model != null) return _model;
            _model = Exists ? JsonConvert.DeserializeObject<Model>(File.ReadAllText(FixtureFile)) : new Model();
            return _model;
        }

        public static IEnumerable<FixtureCase> Cases => Load().Cases;
        public static PrefabFixture Prefab => Load().Prefab;

        public static FixtureCase Find(string name) => Load().Cases.Find(c => c.Name == name);

        /// <summary>ケースのベースの実パス。"@case:" なら、そのケースを当てた出力を返す。見つからなければnull。</summary>
        public static string ResolveOld(FixtureCase c)
        {
            if (c.Old == null || !c.Old.StartsWith(CasePrefix)) return File.Exists(c.Old) ? c.Old : null;
            var dependency = Find(c.Old.Substring(CasePrefix.Length));
            return dependency == null ? null : OutputOf(dependency);
        }

        /// <summary>ケースを当てた出力（テスト実行中はキャッシュする）。当てられなければnull。</summary>
        public static string OutputOf(FixtureCase c)
        {
            if (Outputs.TryGetValue(c.Name, out var cached) && File.Exists(cached)) return cached;
            var old = ResolveOld(c);
            if (old == null || !File.Exists(c.Diff)) return null;
            var output = Path.Combine(Path.GetTempPath(), "fpm_fixture_" + Path.GetRandomFileName());
            PatchEngine.CreateDefault().ApplyFile(old, c.Diff, output);
            Outputs[c.Name] = output;
            return output;
        }
    }
}
