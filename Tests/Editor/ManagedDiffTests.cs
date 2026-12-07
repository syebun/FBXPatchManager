using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.HPatch;
using Syebun.FbxPatchManager.Creator.DiffCreation;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>
    /// 内蔵の差分作成を実データ（LocalFixtures.json）で試す。
    /// hdiffzの差分を当てて得た改変FBXから差分を作り直し、本ツールで当てて一致するか、
    /// プロジェクトにCOCOToolsのhpatchz.dllがあれば、それでも当てられるかを確かめる。
    /// </summary>
    public class ManagedDiffTests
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
        public void RealData_RoundTrips(LocalFixtures.FixtureCase c) => Run(c, false);

        /// <summary>COCOToolsのhpatchz.dllをエディタ内で呼ぶため、明示したときだけ実行する（DLLが落ちるとエディタごと落ちる）。</summary>
        [Explicit, TestCaseSource(nameof(Cases))]
        public void RealData_HPatchzCompatible(LocalFixtures.FixtureCase c) => Run(c, true);

        static void Run(LocalFixtures.FixtureCase c, bool withHPatchz)
        {
            if (c.Old == null) Assert.Ignore(LocalFixtures.FixtureFile + " not found");
            var old = LocalFixtures.ResolveOld(c);
            if (old == null || !File.Exists(c.Diff)) Assert.Ignore("fixture files missing: " + c.Name);
            string hpatchz = null;
            if (withHPatchz && (hpatchz = FindHPatchz()) == null) Assert.Ignore("hpatchz.dll not found under Assets");

            var work = Path.Combine("Temp", "fpm_managed_" + Path.GetRandomFileName());
            Directory.CreateDirectory(work);
            try
            {
                var modified = Path.Combine(work, "new.bin");
                PatchEngine.CreateDefault().ApplyFile(old, c.Diff, modified);

                var diff = Path.Combine(work, "managed.hdiff");
                var sw = Stopwatch.StartNew();
                new ManagedDiffCreator { ShowProgress = false }.Create(old, modified, diff, new[] { "-m-6", "-SD", "-c-zstd-21-24" }, default);
                sw.Stop();
                var size = new FileInfo(diff).Length;
                var hdiffzSize = new FileInfo(c.Diff).Length;
                UnityEngine.Debug.Log($"[FPM test] built-in diff {c.Name}: {size:N0} bytes (hdiffz {hdiffzSize:N0}, {100.0 * size / hdiffzSize:0}%), {sw.Elapsed.TotalSeconds:0.0} s");

                var output = Path.Combine(work, "out.bin");
                PatchEngine.CreateDefault().ApplyFile(old, diff, output);
                Assert.AreEqual(c.ExpectedSha256.ToLowerInvariant(), Sha256Hasher.ComputeFile(output));

                if (hpatchz == null) return;
                File.Copy(old, Path.Combine(work, "old.bin"), true);
                var viaHPatchz = Path.Combine(work, "hpatchz.bin");
                var code = HPatchz.Apply(hpatchz, Path.Combine(work, "old.bin"), diff, viaHPatchz);
                Assert.AreEqual(0, code, "hpatch_unity result");
                Assert.AreEqual(c.ExpectedSha256.ToLowerInvariant(), Sha256Hasher.ComputeFile(viaHPatchz), "hpatchz output");
            }
            finally
            {
                try
                {
                    Directory.Delete(work, true);
                }
                catch (IOException)
                {
                }
            }
        }

        static string FindHPatchz()
        {
            if (UnityEngine.Application.platform != UnityEngine.RuntimePlatform.WindowsEditor) return null;
            var files = Directory.GetFiles("Assets", "hpatchz.dll", SearchOption.AllDirectories);
            return files.Length > 0 ? Path.GetFullPath(files[0]) : null;
        }

        /// <summary>COCOToolsのhpatchz.dll（hpatch_unity）を呼ぶ。パスはANSIで渡るため、プロジェクト相対の英数字パスを使う。</summary>
        static class HPatchz
        {
            [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
            static extern IntPtr LoadLibraryW(string path);

            [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)]
            static extern IntPtr GetProcAddress(IntPtr module, string name);

            [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
            delegate int HPatchUnity(int optionCount,
                [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPStr)] string[] options,
                string oldPath, string diffPath, string outPath);

            public static int Apply(string dll, string oldPath, string diffPath, string outPath)
            {
                var module = LoadLibraryW(dll);
                Assert.AreNotEqual(IntPtr.Zero, module, "LoadLibrary " + dll);
                var entry = GetProcAddress(module, "hpatch_unity");
                Assert.AreNotEqual(IntPtr.Zero, entry, "hpatch_unity not found");
                var f = Marshal.GetDelegateForFunctionPointer<HPatchUnity>(entry);
                return f(0, new string[0], oldPath.Replace('\\', '/'), diffPath.Replace('\\', '/'), outPath.Replace('\\', '/'));
            }
        }
    }
}
