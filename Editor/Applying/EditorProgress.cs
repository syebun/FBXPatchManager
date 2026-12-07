using System;
using System.Threading;
using UnityEditor;

namespace Syebun.FbxPatchManager.Applying
{
    /// <summary>
    /// キャンセル可能なプログレスバーを、メインスレッド上で同期的に更新する IProgress。
    /// キャンセルが押されたら Token を取り消す。
    /// </summary>
    public sealed class EditorProgress : IProgress<float>, IDisposable
    {
        readonly CancellationTokenSource _cts = new CancellationTokenSource();
        readonly bool _enabled;
        string _title;
        string _message;
        DateTime _last = DateTime.MinValue;

        public EditorProgress(string title, bool enabled = true)
        {
            _title = title;
            _enabled = enabled;
        }

        public CancellationToken Token => _cts.Token;

        public void Step(string message)
        {
            _message = message;
            _last = DateTime.MinValue;
            Report(0f);
        }

        public void Report(float value)
        {
            if (!_enabled) return;
            var now = DateTime.UtcNow;
            if ((now - _last).TotalMilliseconds < 100 && value < 1f) return;
            _last = now;
            if (EditorUtility.DisplayCancelableProgressBar(_title, _message, value)) _cts.Cancel();
        }

        public void Dispose()
        {
            if (_enabled) EditorUtility.ClearProgressBar();
            _cts.Dispose();
        }
    }
}
