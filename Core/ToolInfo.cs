using System;
using System.IO;
using Newtonsoft.Json.Linq;
using Syebun.FbxPatchManager.Core.Manifest;

namespace Syebun.FbxPatchManager.Core
{
    /// <summary>ツール自体の版と、読み書きできるマニフェスト形式の版。</summary>
    public static class ToolInfo
    {
        public const string PackageName = "jp.syebun.fbx-patch-manager";
        public const int MinSupportedFormatVersion = 1;
        public const int MaxSupportedFormatVersion = 1;

        /// <summary>画像専用の差分（FPMIMG10）を読める最初の版。この差分を含むパッチは、これより古いツールではE05になる。</summary>
        public const string ImageDiffVersion = "0.10.0";

        /// <summary>package.jsonが見つからないときの版。この版のときは版の要件（E05）を判定しない。</summary>
        public const string UnknownVersion = "0.0.0";

        static string _version;

        /// <summary>
        /// ツールの版。package.jsonの"version"を使う。エディタでは起動時にPackageManagerの情報で確定させ（SetVersion）、
        /// それより前に使われたときはプロジェクトの Packages/ と Library/PackageCache/ からpackage.jsonを探して読む。
        /// </summary>
        public static string Version => _version ?? (_version = PackageJson.FindVersion(Environment.CurrentDirectory) ?? UnknownVersion);

        /// <summary>版が分かっているか（package.jsonを読めたか）。</summary>
        public static bool IsVersionKnown => Version != UnknownVersion;

        /// <summary>エディタ側から、PackageManagerが知っている版を設定する。SemVerでなければ無視する。</summary>
        public static void SetVersion(string version)
        {
            if (SemVer.TryParse(version, out _)) _version = version.Trim();
        }

        /// <summary>本パッケージのpackage.jsonを探して版を読む。</summary>
        internal static class PackageJson
        {
            public static string FindVersion(string projectRoot)
            {
                if (string.IsNullOrEmpty(projectRoot)) return null;
                try
                {
                    foreach (var file in Candidates(projectRoot))
                    {
                        var version = Read(file);
                        if (version != null) return version;
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return null;
            }

            static System.Collections.Generic.IEnumerable<string> Candidates(string root)
            {
                // 埋め込み（VPMやローカル開発）。
                yield return Path.Combine(root, "Packages", PackageName, "package.json");
                // レジストリやGitから入れた場合。
                var cache = Path.Combine(root, "Library", "PackageCache");
                if (Directory.Exists(cache))
                    foreach (var dir in Directory.GetDirectories(cache, PackageName + "@*"))
                        yield return Path.Combine(dir, "package.json");
                // フォルダ名が違う埋め込み。
                var packages = Path.Combine(root, "Packages");
                if (Directory.Exists(packages))
                    foreach (var dir in Directory.GetDirectories(packages))
                        yield return Path.Combine(dir, "package.json");
            }

            /// <summary>本パッケージのpackage.jsonなら"version"を返す。</summary>
            public static string Read(string file)
            {
                if (!File.Exists(file)) return null;
                try
                {
                    var json = JObject.Parse(File.ReadAllText(file));
                    if ((string)json["name"] != PackageName) return null;
                    var version = (string)json["version"];
                    return SemVer.TryParse(version, out _) ? version.Trim() : null;
                }
                catch (Newtonsoft.Json.JsonException)
                {
                    return null;
                }
            }
        }
    }
}
