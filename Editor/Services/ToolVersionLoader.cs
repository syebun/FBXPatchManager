using Syebun.FbxPatchManager.Core;
using UnityEditor;

namespace Syebun.FbxPatchManager.Services
{
    /// <summary>
    /// 起動時（スクリプトの再読み込みごと）に、PackageManagerが知っている本パッケージの版をToolInfo.Versionに設定する。
    /// パッケージがプロジェクトの外（file:参照など）にあっても、package.jsonの版を使えるようにするため。
    /// </summary>
    [InitializeOnLoad]
    static class ToolVersionLoader
    {
        static ToolVersionLoader()
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ToolVersionLoader).Assembly);
            if (info != null && info.name == ToolInfo.PackageName) ToolInfo.SetVersion(info.version);
        }
    }
}
