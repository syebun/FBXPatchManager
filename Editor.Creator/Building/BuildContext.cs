using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Localization;
using Syebun.FbxPatchManager.Logging;
using Syebun.FbxPatchManager.Services;

namespace Syebun.FbxPatchManager.Creator.Building
{
    /// <summary>差分の元にするファイル（元FBXの1つの版、または古い版の出力）。</summary>
    sealed class BuildBase
    {
        public string Label;
        /// <summary>BaseKinds.Original / BaseKinds.PreviousOutput</summary>
        public string Kind;
        public string FullPath;
        public long Size;
        public string Sha256;
        /// <summary>パッチプロジェクトの登録（古い版の出力ならnull）。</summary>
        public BaseInfo Info;
    }

    /// <summary>古い版で利用者の手元にある出力ファイル。履歴と、更新用の差分のベースに使う。</summary>
    sealed class OlderOutput
    {
        public VersionInfo Version;
        /// <summary>ファイル。用意できなければnull（履歴だけに使う）。</summary>
        public string FullPath;
        public long Size;
        public string Sha256;
    }

    /// <summary>1回のビルドの材料と、画面とのやり取り。Disposeで一時フォルダを消す。</summary>
    sealed class BuildContext : IDisposable
    {
        readonly IBuildInteraction _ui;
        readonly CancellationTokenSource _cancel = new CancellationTokenSource();

        public PatchProject Project { get; }
        public VersionInfo Version { get; }
        public BuildResult Result { get; }
        /// <summary>一時フォルダ（絶対パス）。</summary>
        public string Temp { get; }

        /// <summary>ビルドする版の改変ファイルと、そのハッシュ。</summary>
        public string Modified;
        public string SourceSha256;
        public List<OlderOutput> Older = new List<OlderOutput>();
        public List<BuildBase> Bases = new List<BuildBase>();
        /// <summary>HDiffPatch形式の差分を作るときのオプション。</summary>
        public List<string> Options;

        public BuildContext(PatchProject project, VersionInfo version, IBuildInteraction ui)
        {
            Project = project;
            Version = version;
            _ui = ui;
            Result = new BuildResult { Version = version.version };
            Temp = FpmPaths.CreateTempDirectory();
        }

        public string VersionLabel => PatchVersions.Display(Version.version);
        public CancellationToken Token => _cancel.Token;

        /// <summary>進捗表示を進める。キャンセルされていれば中止する。</summary>
        public void Step(string message, float progress)
        {
            if (_ui.Progress(message, progress)) throw new OperationCanceledException();
        }

        /// <summary>時間のかかる作業の進み具合を、全体のstartからsizeの範囲に割り当てる。</summary>
        public BuildProgress Progress(string message, float start, float size) => new BuildProgress(_ui, _cancel, message, start, size);

        /// <summary>確認の要る警告を出す。続行しなければ中止する。</summary>
        public void Confirm(FpmWarningCode code, string detail)
        {
            Result.Warn(code, detail);
            FpmLog.Warn(code.ToString().Substring(0, 3) + ": " + detail);
            if (!_ui.ConfirmWarning(code, detail)) throw new OperationCanceledException();
        }

        /// <summary>古い版と同じ出力になるのは入力の誤り（B01）。</summary>
        public void EnsureNewOutput(string outputSha)
        {
            var same = Older.FirstOrDefault(o => Sha256Hasher.Equal(o.Sha256, outputSha));
            if (same == null) return;
            throw new FpmException(FpmErrorCode.B01BuildVerifyFailed,
                L.Tr("build.invalidInput", L.Tr("build.sameOutput", PatchVersions.Display(same.Version.version), VersionLabel)));
        }

        /// <summary>ビルドしたときの改変ファイルのハッシュ（以前の記録では、出力のハッシュと同じ）。</summary>
        public static string SourceShaAtBuild(VersionInfo v) => string.IsNullOrEmpty(v.builtSourceSha256) ? v.builtOutputSha256 : v.builtSourceSha256;

        public void Dispose()
        {
            _cancel.Dispose();
            try
            {
                Directory.Delete(Temp, true);
            }
            catch (IOException)
            {
            }
        }
    }
}
