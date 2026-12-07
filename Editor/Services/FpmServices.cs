using System;
using System.Collections.Generic;
using System.Linq;
using Syebun.FbxPatchManager.Applying;
using Syebun.FbxPatchManager.Core.Abstractions;
using Syebun.FbxPatchManager.Core.Compression;
using Syebun.FbxPatchManager.Core.Detection;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.HPatch;
using Syebun.FbxPatchManager.Core.Records;
using Syebun.FbxPatchManager.Discovery;
using Syebun.FbxPatchManager.Logging;
using Syebun.FbxPatchManager.Targets;
using UnityEditor;

namespace Syebun.FbxPatchManager.Services
{
    /// <summary>
    /// サービスの組み立てをここ1か所に集める（内部設計書4.1）。
    /// 拡張点（IDiffApplier・IDecompressor・ITargetHandler）は TypeCache で見つけた実装を
    /// [FpmOrder] の小さい順に登録する。同じキーの実装は先に登録したものが使われる。
    /// </summary>
    public static class FpmServices
    {
        static PatchEngine _engine;
        static TargetHandlerRegistry _targets;
        static HashCache _hashCache;
        static ApplyRecordStore _records;

        public static PatchEngine Engine => _engine ?? (_engine = BuildEngine());
        public static TargetHandlerRegistry TargetHandlers => _targets ?? (_targets = BuildTargets());
        public static HashCache HashCache => _hashCache ?? (_hashCache = new HashCache(FpmPaths.HashCacheFile));
        public static ApplyRecordStore Records => _records ?? (_records = new ApplyRecordStore(FpmPaths.RecordsFile));

        public static IFileCatalog CreateCatalog() => new UnityFileCatalog();
        public static CachedHashProvider CreateHashProvider() => new CachedHashProvider(HashCache);
        public static BaseResolver CreateResolver(IFileCatalog catalog, IHashProvider hasher) => new BaseResolver(catalog, hasher);
        public static ApplyService CreateApplyService() => new ApplyService(Engine, TargetHandlers, Records, HashCache);

        /// <summary>テストや設定変更のあとに作り直す。</summary>
        public static void Reset()
        {
            _engine = null;
            _targets = null;
            _hashCache = null;
            _records = null;
        }

        static PatchEngine BuildEngine()
        {
            var appliers = new DiffApplierRegistry();
            foreach (var a in Discover<IDiffApplier>()) appliers.Register(a);
            var decompressors = new DecompressorRegistry();
            foreach (var d in Discover<IDecompressor>()) decompressors.Register(d);
            return new PatchEngine(appliers, decompressors);
        }

        static TargetHandlerRegistry BuildTargets()
        {
            var registry = new TargetHandlerRegistry();
            foreach (var h in Discover<ITargetHandler>()) registry.Register(h);
            return registry;
        }

        /// <summary>TかTを実装する型を見つけ、[FpmOrder]の順にインスタンスを作る。</summary>
        public static IEnumerable<T> Discover<T>()
        {
            var types = TypeCache.GetTypesDerivedFrom<T>()
                .Where(t => !t.IsAbstract && !t.IsInterface && !t.ContainsGenericParameters && t.GetConstructor(Type.EmptyTypes) != null)
                .OrderBy(FpmOrderAttribute.Of)
                .ThenBy(t => t.FullName, StringComparer.Ordinal);
            foreach (var type in types)
            {
                T instance;
                try
                {
                    instance = (T)Activator.CreateInstance(type);
                }
                catch (Exception e)
                {
                    FpmLog.Warn($"failed to create {type.FullName}: {e.Message}");
                    continue;
                }
                yield return instance;
            }
        }
    }
}
