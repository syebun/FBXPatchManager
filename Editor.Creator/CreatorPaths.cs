using System;
using System.IO;
using System.Text;
using Syebun.FbxPatchManager.Services;

namespace Syebun.FbxPatchManager.Creator
{
    /// <summary>台帳に書くパスの変換。プロジェクト内は相対パス、外は絶対パスで持つ。</summary>
    public static class CreatorPaths
    {
        public static string Resolve(string stored)
        {
            if (string.IsNullOrEmpty(stored)) return null;
            return Path.IsPathRooted(stored) ? Path.GetFullPath(stored) : FpmPaths.ToFull(stored);
        }

        public static string ToStored(string fullOrRelative)
        {
            if (string.IsNullOrEmpty(fullOrRelative)) return "";
            var full = Path.IsPathRooted(fullOrRelative) ? fullOrRelative : FpmPaths.ToFull(fullOrRelative);
            return FpmPaths.ToProjectRelative(full);
        }

        /// <summary>プロジェクトのAssets配下にあるか（ヒントのパスにできるか）。</summary>
        public static bool IsAssetPath(string stored) =>
            !string.IsNullOrEmpty(stored) && !Path.IsPathRooted(stored) && stored.StartsWith("Assets/", StringComparison.Ordinal);

        /// <summary>パッケージ内のファイル名に使える英数字だけの名前にする。</summary>
        public static string Ascii(string name)
        {
            var sb = new StringBuilder();
            foreach (var c in name ?? "")
                sb.Append(c < 128 && (char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_') ? c : '_');
            var s = sb.ToString().Trim('_', '.');
            return string.IsNullOrEmpty(s) ? "base" : s;
        }
    }
}
