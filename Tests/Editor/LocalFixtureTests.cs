using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NUnit.Framework;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.HPatch;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>
    /// 実データ（LocalFixtures.json）で、適用結果がhpatchzの結果と一致するかを確かめる。
    /// 設定ファイルがなければ無視する。
    /// </summary>
    public class LocalFixtureTests
    {
        static IEnumerable<LocalFixtures.FixtureCase> Cases()
        {
            var any = false;
            foreach (var c in LocalFixtures.Cases)
            {
                any = true;
                yield return c;
            }
            if (!any) yield return new LocalFixtures.FixtureCase { Name = "(no fixtures)" };
        }

        [TestCaseSource(nameof(Cases))]
        public void Apply_MatchesExpectedHash(LocalFixtures.FixtureCase c)
        {
            if (c.Old == null) Assert.Ignore(LocalFixtures.FixtureFile + " not found");
            var old = LocalFixtures.ResolveOld(c);
            if (old == null || !File.Exists(c.Diff)) Assert.Ignore("fixture files missing: " + c.Name);

            var output = Path.Combine(Path.GetTempPath(), "fpm_fixture_" + Path.GetRandomFileName());
            try
            {
                var sw = Stopwatch.StartNew();
                PatchEngine.CreateDefault().ApplyFile(old, c.Diff, output);
                sw.Stop();
                var sha = Sha256Hasher.ComputeFile(output);
                UnityEngine.Debug.Log($"[FPM test] {c.Name}: {sw.ElapsedMilliseconds} ms, {new FileInfo(output).Length} bytes, {sha}");
                Assert.AreEqual(c.ExpectedSha256.ToLowerInvariant(), sha);
            }
            finally
            {
                if (File.Exists(output)) File.Delete(output);
            }
        }
    }
}
