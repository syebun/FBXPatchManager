using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Creator.Building;
using Syebun.FbxPatchManager.Localization;
using UnityEditor;

namespace Syebun.FbxPatchManager.Creator.UI
{
    /// <summary>キャンセルできるプログレスバーと、B03の確認ダイアログ。</summary>
    sealed class EditorBuildInteraction : IBuildInteraction
    {
        public bool Progress(string message, float progress) =>
            EditorUtility.DisplayCancelableProgressBar("FBX Patch Manager", message, progress);

        public bool ConfirmWarning(FpmWarningCode code, string detail)
        {
            EditorUtility.ClearProgressBar();
            var shortCode = code.ToString().Substring(0, 3);
            var hint = code == FpmWarningCode.B03DiffTooLarge ? L.Tr("build.largeDiffHint") : L.Tr("build.sameVersionHint");
            return EditorUtility.DisplayDialog($"{shortCode}: {L.Tr("warning." + shortCode)}", detail + "\n\n" + hint,
                L.Tr("build.continue"), L.Tr("confirm.cancel"));
        }
    }
}
