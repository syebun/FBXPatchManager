using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Manifest;
using UnityEngine;

namespace Syebun.FbxPatchManager.Importing
{
    /// <summary>
    /// パッチ（.fbxpatch・.texpatch）のインポート結果。マニフェストの内容と検証結果だけを持ち、差分の中身は持たない
    /// （適用時にパッチから直接読む）。
    /// </summary>
    public class FbxPatchAsset : ScriptableObject
    {
        [SerializeField] string manifestJson;
        [SerializeField] string patchId;
        [SerializeField] string displayName;
        [SerializeField] string version;
        [SerializeField] string author;
        [SerializeField] string readme;
        [SerializeField] string errorCode;
        [SerializeField] string errorDetail;

        // 読み直したマニフェストと、その元になったJSON。
        // 同じパスの.fbxpatchを上書きして取り込み直すと、Unityはこのオブジェクトをそのまま使い回し、
        // シリアライズされた項目だけを書き換える。JSONが変わっていたら読み直す。
        [System.NonSerialized] PatchManifest _manifest;
        [System.NonSerialized] string _manifestSource;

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
                if (!IsValid || string.IsNullOrEmpty(manifestJson))
                {
                    _manifest = null;
                    _manifestSource = null;
                    return null;
                }
                if (_manifest != null && ReferenceEquals(_manifestSource, manifestJson)) return _manifest;
                if (_manifest != null && _manifestSource == manifestJson)
                {
                    _manifestSource = manifestJson;
                    return _manifest;
                }
                _manifestSource = manifestJson;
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
            _manifestSource = json;
            patchId = manifest.Id;
            displayName = manifest.DisplayName;
            version = manifest.Version;
            author = manifest.Author;
            readme = readmeText;
        }

        internal void SetError(FpmException e)
        {
            _manifest = null;
            _manifestSource = null;
            errorCode = e.ShortCode;
            errorDetail = e.Detail;
        }
    }
}
