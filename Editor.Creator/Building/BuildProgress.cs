using System;
using System.Threading;

namespace Syebun.FbxPatchManager.Creator.Building
{
    /// <summary>ビルドの1つの作業の進み具合を、全体の進捗表示に直して伝える。キャンセルされたらTokenを取り消す。</summary>
    sealed class BuildProgress : IProgress<float>
    {
        /// <summary>表示を更新する間隔。細かく呼ばれても、表示の更新で遅くならないようにする。</summary>
        const double IntervalMilliseconds = 100;

        readonly IBuildInteraction _ui;
        readonly CancellationTokenSource _cancel;
        readonly string _message;
        readonly float _start;
        readonly float _size;
        DateTime _last;

        public BuildProgress(IBuildInteraction ui, CancellationTokenSource cancel, string message, float start, float size)
        {
            _ui = ui;
            _cancel = cancel;
            _message = message;
            _start = start;
            _size = size;
            Show(0f);
            Token.ThrowIfCancellationRequested();
        }

        public CancellationToken Token => _cancel.Token;

        public void Report(float value)
        {
            if ((DateTime.UtcNow - _last).TotalMilliseconds >= IntervalMilliseconds) Show(value);
        }

        void Show(float value)
        {
            _last = DateTime.UtcNow;
            if (_ui.Progress(_message, _start + _size * value)) _cancel.Cancel();
        }
    }
}
