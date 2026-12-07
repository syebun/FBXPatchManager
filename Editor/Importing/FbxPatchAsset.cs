using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Manifest;
using UnityEngine;

namespace Syebun.FbxPatchManager.Importing
{
    /// <summary>
    /// .fbxpatchのインポート結果。マニフェストの内容と検証結果だけを持ち、差分の中身は持たない
    /// （適用時に.fbxpatchから直接読む）。
    /// </summary>
    public sealed class FbxPatchAsset : ScriptableObject
    {
        [SerializeField] string manifestJson;
        [SerializeField] string patchId;
        [SerializeField] string displayName;
        [SerializeField] string version;
        [SerializeField] string author;
        [SerializeField] string readme;
        [SerializeField] string errorCode;
        [SerializeField] string errorDetail;

        PatchManifest _manifest;

        public string ManifestJson => manifestJson;
        public string PatchId => patchId;
        public string DisplayName => displayName;
        public string Version => version;
        public string Author => author;
        public string Readme => readme;
        public bool IsValid => string.IsNullOrEmpty(errorCode);
        public string ErrorCode => errorCode;
        public string ErrorDetail => errorDetail;

        /// <summary>マニフェスト（検証済み）。不正なパッチではnull。</summary>
        public PatchManifest Manifest
        {
            get
            {
                if (_manifest != null || !IsValid || string.IsNullOrEmpty(manifestJson)) return _manifest;
                try
                {
                    _manifest = ManifestSerializer.Deserialize(manifestJson);
                }
                catch (FpmException)
                {
                    _manifest = null;
                }
                return _manifest;
            }
        }

        internal void SetManifest(string json, PatchManifest manifest, string readmeText)
        {
            manifestJson = json;
            _manifest = manifest;
            patchId = manifest.Id;
            displayName = manifest.DisplayName;
            version = manifest.Version;
            author = manifest.Author;
            readme = readmeText;
        }

        internal void SetError(FpmException e)
        {
            errorCode = e.ShortCode;
            errorDetail = e.Detail;
        }
    }
}
