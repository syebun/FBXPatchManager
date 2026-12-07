using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Core.Hashing;

namespace Syebun.FbxPatchManager.Discovery
{
    /// <summary>HashCacheを使うハッシュ計算。検出の表示用で、適用の直前には使わない（内部設計書7.1）。</summary>
    public sealed class CachedHashProvider : IHashProvider
    {
        readonly HashCache _cache;

        public CachedHashProvider(HashCache cache)
        {
            _cache = cache;
        }

        public string GetSha256(CatalogFile file)
        {
            if (_cache.TryGet(file.AssetPath, file.Size, file.LastWriteTimeUtc, out var sha)) return sha;
            sha = Sha256Hasher.ComputeFile(file.FullPath);
            _cache.Set(file.AssetPath, file.Size, file.LastWriteTimeUtc, sha);
            return sha;
        }

        public void Flush() => _cache.Save();
    }
}
