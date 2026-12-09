using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Logging;
using Syebun.FbxPatchManager.Services;
using Syebun.FbxPatchManager.Settings;
using UnityEngine;

namespace Syebun.FbxPatchManager.Creator.DiffCreation
{
    /// <summary>
    /// HDiffPatchのhdiffz.dll（COCOToolsと同じ hdiff_unity の入口）を呼ぶ（内部設計書9.1）。
    /// DLLは同梱せず、設定のパスかプロジェクト内のものを実行時に読み込む。同名のプラグインが既にあっても衝突しないためである。
    /// パスはANSIで渡るため、入出力はプロジェクトのTemp配下に英数字の名前で置き、相対パスで渡す。
    /// </summary>
    [FpmOrder(0)]
    public sealed class HDiffzNativeCreator : IDiffCreator
    {
        const string DllName = "hdiffz.dll";
        const string EntryPoint = "hdiff_unity";

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryW(string path);

        [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        static extern IntPtr GetProcAddress(IntPtr module, string name);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        delegate int HDiffUnity(string oldFile, string newFile, string outFile,
            [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPStr)] string[] options, int optionCount);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        delegate void OutputCallback(string message);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate void RegisterCallback(OutputCallback callback);

        static IntPtr _module;
        static string _modulePath;
        static HDiffUnity _hdiff;
        // ネイティブ側が保持するため、GCされないよう静的に持つ。
        static OutputCallback _log;
        static OutputCallback _error;
        static readonly ConcurrentQueue<string> Messages = new ConcurrentQueue<string>();
        static readonly object Gate = new object();

        public string Name => "hdiffz";

        public bool IsAvailable(out string reason)
        {
            if (Application.platform != RuntimePlatform.WindowsEditor)
            {
                reason = Localization.L.Tr("creator.hdiffz.windowsOnly");
                return false;
            }
            var path = FindDll();
            if (path == null)
            {
                reason = Localization.L.Tr("creator.hdiffz.notFound");
                return false;
            }
            reason = FpmPaths.ToProjectRelative(path);
            return true;
        }

        /// <summary>設定のパス、なければプロジェクトのAssets・Packagesから hdiffz.dll を探す。</summary>
        // プロジェクト全体を探すのは重い（パッチプロジェクトのインスペクターが再描画ごとに呼ぶ）。
        // 見つけた結果を覚えておき、プロジェクトに変更があったら探し直す。
        static string _found;
        static bool _searched;

        [UnityEditor.InitializeOnLoadMethod]
        static void Init() => UnityEditor.EditorApplication.projectChanged += () => _searched = false;

        public static string FindDll()
        {
            var configured = FpmSettings.HDiffzPath;
            if (!string.IsNullOrEmpty(configured) && File.Exists(configured)) return Path.GetFullPath(configured);
            if (_searched && (_found == null || File.Exists(_found))) return _found;
            _found = SearchProject();
            _searched = true;
            return _found;
        }

        static string SearchProject()
        {
            foreach (var root in new[] { "Assets", "Packages" })
            {
                var dir = Path.Combine(FpmPaths.ProjectRoot, root);
                if (!Directory.Exists(dir)) continue;
                var found = Directory.GetFiles(dir, DllName, SearchOption.AllDirectories)
                    .OrderBy(p => p.IndexOf("x86_64", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : 1)
                    .FirstOrDefault();
                if (found != null) return found;
            }
            return null;
        }

        public void Create(string oldPath, string newPath, string outPath, IReadOnlyList<string> options, CancellationToken token)
        {
            if (!IsAvailable(out var reason)) throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, reason);
            var hdiff = Load();

            var work = FpmPaths.CreateTempDirectory();
            var relOld = Relative(Path.Combine(work, "old.bin"));
            var relNew = Relative(Path.Combine(work, "new.bin"));
            var relOut = Relative(Path.Combine(work, "out.hdiff"));
            try
            {
                File.Copy(oldPath, FpmPaths.ToFull(relOld), true);
                File.Copy(newPath, FpmPaths.ToFull(relNew), true);
                var args = options.Where(o => !string.IsNullOrWhiteSpace(o)).ToArray();

                while (Messages.TryDequeue(out _)) { }
                int code;
                lock (Gate)
                {
                    // ネイティブ処理は途中で止められないため、別スレッドで走らせて完了を待つ（キャンセルはベースの間で受ける）。
                    var task = Task.Run(() => hdiff(relOld, relNew, relOut, args, args.Length));
                    while (!task.Wait(50)) { }
                    code = task.Result;
                }
                var log = string.Join("\n", Messages.ToArray());
                if (code != 0)
                    throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, $"hdiffz returned {code} ({ResultName(code)})\n{Tail(log)}");
                if (!File.Exists(FpmPaths.ToFull(relOut)))
                    throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, "hdiffz produced no output");
                File.Copy(FpmPaths.ToFull(relOut), outPath, true);
                FpmLog.Info($"hdiffz: {Path.GetFileName(outPath)} {new FileInfo(outPath).Length} bytes");
            }
            catch (IOException e)
            {
                throw new FpmException(FpmErrorCode.E06FileAccess, e.Message, e);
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
            token.ThrowIfCancellationRequested();
        }

        static HDiffUnity Load()
        {
            var path = FindDll();
            if (_hdiff != null && string.Equals(path, _modulePath, StringComparison.OrdinalIgnoreCase)) return _hdiff;

            _module = LoadLibraryW(path);
            if (_module == IntPtr.Zero)
                throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, $"failed to load {DllName} (error {Marshal.GetLastWin32Error()})");
            var entry = GetProcAddress(_module, EntryPoint);
            if (entry == IntPtr.Zero)
                throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, $"{EntryPoint} not found in {DllName}");
            _hdiff = Marshal.GetDelegateForFunctionPointer<HDiffUnity>(entry);
            _modulePath = path;

            // ログの受け取り口（COCOToolsのDLLにはある。なければ無視する）。
            _log = m => Messages.Enqueue(m);
            _error = m => Messages.Enqueue("[error] " + m);
            Register("RegisterDelegate", _log);
            Register("RegisterErrorDelegate", _error);
            return _hdiff;
        }

        static void Register(string name, OutputCallback callback)
        {
            var p = GetProcAddress(_module, name);
            if (p == IntPtr.Zero) return;
            Marshal.GetDelegateForFunctionPointer<RegisterCallback>(p)(callback);
        }

        static string Relative(string full) => FpmPaths.ToProjectRelative(full);

        static string Tail(string log) => log.Length > 2000 ? log.Substring(log.Length - 2000) : log;

        static string ResultName(int code)
        {
            switch (code)
            {
                case 1: return "OPTIONS_ERROR";
                case 2: return "OPENREAD_ERROR";
                case 3: return "OPENWRITE_ERROR";
                case 4: return "FILECLOSE_ERROR";
                case 5: return "MEM_ERROR";
                case 6: return "DIFF_ERROR";
                case 7: return "PATCH_ERROR";
                default: return "ERROR";
            }
        }
    }
}
