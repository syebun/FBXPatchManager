using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace Syebun.FbxPatchManager.Core.ImageDiff
{
    /// <summary>
    /// いくつかの仕事を別スレッドで並べて進める。呼び出し元のスレッドは、終わるまで進み具合の通知だけを行う
    /// （Unityの進捗表示とキャンセルの判定は、メインスレッドでしか行えないため）。
    /// </summary>
    internal static class ParallelWork
    {
        const int MaxThreads = 8;
        const int PollMilliseconds = 50;

        public static int Threads => Math.Max(1, Math.Min(MaxThreads, Environment.ProcessorCount));

        /// <param name="count">仕事の数。jobには0からの番号を渡す。</param>
        /// <param name="report">進み具合を通知する処理。呼び出し元のスレッドで、一定の間隔で呼ぶ。</param>
        /// <param name="token">取り消されたら、残りの仕事は始めない。進行中の仕事はjobの側で確かめる。</param>
        public static void Run(int count, Action<int> job, Action report, CancellationToken token)
        {
            if (count <= 0) return;
            var next = -1;
            var failed = false;
            void Work()
            {
                while (!Volatile.Read(ref failed) && !token.IsCancellationRequested)
                {
                    var i = Interlocked.Increment(ref next);
                    if (i >= count) return;
                    try
                    {
                        job(i);
                    }
                    catch
                    {
                        Volatile.Write(ref failed, true);
                        throw;
                    }
                }
            }

            var tasks = new Task[Math.Min(count, Threads)];
            for (var i = 0; i < tasks.Length; i++)
                tasks[i] = Task.Factory.StartNew(Work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            // 例外が起きても、全部が止まるまで待ってから投げる（使っているメモリを先に解放しないため）。
            ExceptionDispatchInfo error = null;
            while (true)
            {
                try
                {
                    if (Task.WaitAll(tasks, PollMilliseconds)) break;
                }
                catch (AggregateException e)
                {
                    foreach (var inner in e.Flatten().InnerExceptions)
                        if (error == null || error.SourceException is OperationCanceledException) error = ExceptionDispatchInfo.Capture(inner);
                    break;
                }
                try
                {
                    if (error == null) report?.Invoke();
                }
                catch (Exception e)
                {
                    error = ExceptionDispatchInfo.Capture(e);
                    Volatile.Write(ref failed, true);
                }
            }
            error?.Throw();
            token.ThrowIfCancellationRequested();
        }
    }
}
