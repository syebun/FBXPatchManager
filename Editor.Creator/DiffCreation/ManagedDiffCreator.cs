using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Core.HDiff;
using Syebun.FbxPatchManager.Logging;
using UnityEditor;

namespace Syebun.FbxPatchManager.Creator.DiffCreation
{
    /// <summary>
    /// 本ツール内蔵（C#）の差分作成。外部のDLLなしで、どの環境でも使える。
    /// hdiffz.dllが使えるときはそちらを優先する（[FpmOrder]が大きいため）。
    /// 大きなファイルでは時間がかかるため、別スレッドで作り、進み具合と中止ボタンを出す。
    /// </summary>
    [FpmOrder(100)]
    public sealed class ManagedDiffCreator : IDiffCreator
    {
        /// <summary>falseなら進捗表示を出さない（テスト用）。</summary>
        public bool ShowProgress = true;

        public string Name => "built-in";

        public bool IsAvailable(out string reason)
        {
            reason = Localization.L.Tr("creator.builtin");
            return true;
        }

        public void Create(string oldPath, string newPath, string outPath, IReadOnlyList<string> options, CancellationToken token)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                var progress = new LatestProgress();
                var task = Task.Run(() => HDiffSf20Creator.CreateFile(oldPath, newPath, outPath, options, progress, cts.Token));
                var title = Localization.L.Tr("creator.builtinProgress", Path.GetFileName(oldPath));
                try
                {
                    while (!task.Wait(100))
                    {
                        if (ShowProgress && EditorUtility.DisplayCancelableProgressBar("FBX Patch Manager", title, progress.Value))
                            cts.Cancel();
                    }
                }
                catch (AggregateException e)
                {
                    var inner = e.GetBaseException();
                    if (inner is OperationCanceledException) throw new OperationCanceledException();
                    if (inner is IOException) throw new FpmException(FpmErrorCode.E06FileAccess, inner.Message, inner);
                    if (inner is FpmException) throw inner;
                    throw new FpmException(FpmErrorCode.B01BuildVerifyFailed, inner.Message, inner);
                }
            }
            FpmLog.Info($"built-in diff: {Path.GetFileName(outPath)} {new FileInfo(outPath).Length} bytes ({sw.Elapsed.TotalSeconds:0.0}s)");
        }

        sealed class LatestProgress : IProgress<float>
        {
            volatile float _value;
            public float Value => _value;
            public void Report(float value) => _value = value;
        }
    }
}
