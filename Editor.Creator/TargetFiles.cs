using System;
using System.IO;
using System.Linq;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Targets;
using UnityEngine;

namespace Syebun.FbxPatchManager.Creator
{
    /// <summary>
    /// パッチプロジェクトで、元ファイル（ベース）と改変ファイルに指定できるファイルを、出力の設定の種別で絞る。
    /// FBXならFBXだけ、テクスチャなら画像だけを受け付ける。
    /// </summary>
    public static class TargetFiles
    {
        /// <summary>種別に合うファイルか（拡張子で判定する）。</summary>
        public static bool Matches(string path, string targetType)
        {
            if (string.IsNullOrEmpty(path)) return false;
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return targetType == TargetTypes.Texture
                ? TextureTargetHandler.CommonExtensions.Contains(ext)
                : ext == ".fbx";
        }

        /// <summary>オブジェクト欄で受け付けるアセットの型。</summary>
        public static Type ObjectType(string targetType) => targetType == TargetTypes.Texture ? typeof(Texture) : typeof(GameObject);

        /// <summary>ファイル選択ダイアログの絞り込み（EditorUtility.OpenFilePanelWithFiltersの形式）。</summary>
        public static string[] PanelFilters(string targetType) => targetType == TargetTypes.Texture
            ? new[] { "Image", string.Join(",", TextureTargetHandler.CommonExtensions.Select(e => e.TrimStart('.'))) }
            : new[] { "FBX", "fbx" };

        /// <summary>種別の表示名。</summary>
        public static string DisplayName(string targetType) => targetType == TargetTypes.Texture ? Localization.L.Tr("creator.texture") : "FBX";
    }
}
