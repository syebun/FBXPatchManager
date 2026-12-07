using System.Collections.Generic;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Detection;
using Syebun.FbxPatchManager.Core.Manifest;

namespace Syebun.FbxPatchManager.Applying
{
    /// <summary>適用の指示。画面からもテストからも同じ形で渡す。</summary>
    public sealed class ApplyRequest
    {
        /// <summary>.fbxpatchのパス（Assets/... または絶対パス）。</summary>
        public string PatchFilePath;
        public PatchManifest Manifest;
        public PatchTarget Target;
        /// <summary>適用元のファイル（検出結果）。</summary>
        public FileMatch Source;
        /// <summary>ApplyModes.Overwrite / ApplyModes.Separate</summary>
        public string Mode = ApplyModes.Overwrite;
        /// <summary>別ファイル出力の出力先フォルダ（Assets/...）。</summary>
        public string OutputFolder;
        /// <summary>別ファイル出力のファイル名。</summary>
        public string OutputFileName;
        /// <summary>上書きモードでバックアップを取るか。</summary>
        public bool Backup = true;
        /// <summary>進捗バーを出すか（テストでは出さない）。</summary>
        public bool ShowProgress = true;
    }

    /// <summary>適用の結果。</summary>
    public sealed class ApplyOutcome : OperationResult
    {
        public string OutputAssetPath;
        public string OutputGuid;
        public string BackupPath;
        public string Mode;
        public PatchBase UsedBase;
        public double Seconds;
        public List<string> CreatedOrUpdated { get; } = new List<string>();
    }
}
