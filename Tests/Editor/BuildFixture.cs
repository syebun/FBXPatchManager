using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Syebun.FbxPatchManager.Applying;
using Syebun.FbxPatchManager.Core;
using Syebun.FbxPatchManager.Core.Detection;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Core.Package;
using Syebun.FbxPatchManager.Creator;
using Syebun.FbxPatchManager.Creator.Building;
using Syebun.FbxPatchManager.Creator.DiffCreation;
using Syebun.FbxPatchManager.Services;
using UnityEditor;
using UnityEngine;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>ビルドと適用のテストの準備と後始末。テクスチャのパッチプロジェクトを一時フォルダに作る。</summary>
    sealed class BuildFixture : IDisposable
    {
        /// <summary>確認にはAnswerで答え、聞かれた警告を覚えておく。</summary>
        public sealed class Interaction : IBuildInteraction
        {
            public bool Answer = true;
            public readonly List<FpmWarningCode> Asked = new List<FpmWarningCode>();

            public bool Progress(string message, float progress) => false;

            public bool ConfirmWarning(FpmWarningCode code, string detail)
            {
                Asked.Add(code);
                return Answer;
            }
        }

        readonly TestAssets _assets = new TestAssets();
        readonly string _id = "FPM test " + Path.GetRandomFileName().Replace(".", "");
        readonly string _buildFolder;
        readonly string _modifiedFolder;

        public PatchProject Project { get; private set; }
        public Interaction Ui { get; } = new Interaction();
        public string Folder => _assets.Folder;

        public BuildFixture()
        {
            _buildFolder = Path.Combine(FpmPaths.TempRoot, "test-builds", _id);
            _modifiedFolder = Path.Combine(FpmPaths.TempRoot, "test-modified", _id);
        }

        /// <summary>アセットとして置く。戻り値はアセットのパス。</summary>
        public string Asset(string name, byte[] data)
        {
            File.WriteAllBytes(_assets.Full(name), data);
            AssetDatabase.ImportAsset(_assets.Path_(name), ImportAssetOptions.ForceSynchronousImport);
            return _assets.Path_(name);
        }

        /// <summary>プロジェクトのアセットにはせずに置く（改変ファイル用）。戻り値は絶対パス。</summary>
        public string Hidden(string name, byte[] data)
        {
            Directory.CreateDirectory(_modifiedFolder);
            var path = Path.Combine(_modifiedFolder, name);
            File.WriteAllBytes(path, data);
            return path;
        }

        public PatchProject CreateProject(string basePath, string modifiedPath)
        {
            var p = ScriptableObject.CreateInstance<PatchProject>();
            p.displayName = _id;
            p.buildFolder = _buildFolder;
            p.sizeWarningRatio = 1f;
            p.target.type = TargetTypes.Texture;
            p.target.key = "tex";
            p.target.outputFileName = "tex_mod.png";
            p.versions.Add(new VersionInfo { version = "1.0.0", modifiedPath = modifiedPath });
            AddBase(p, "Ver1.0", basePath);
            AssetDatabase.CreateAsset(p, _assets.Path_("project.asset"));
            return Project = p;
        }

        public static void AddBase(PatchProject p, string label, string path) =>
            p.bases.Add(new BaseInfo { label = label, path = path, hintPath = path, hintFileName = Path.GetFileName(path) });

        public BuildResult Build() => new PatchBuilder(new ManagedDiffCreator { ShowProgress = false }, FpmServices.Engine).Build(Project, Ui);

        /// <summary>利用者と同じ処理で当てる。戻り値は出力のアセットのパス。</summary>
        public string Apply(string packagePath, string sourcePath, string mode = ApplyModes.Separate)
        {
            PatchManifest manifest;
            using (var package = PatchPackage.Open(packagePath)) manifest = package.Manifest;
            var file = FpmServices.CreateCatalog().Find(sourcePath);
            var match = BaseResolver.Classify(manifest, manifest.Target, file, Sha256Hasher.ComputeFile(file.FullPath), true);
            Assert.IsNotNull(match?.Base, "source must match a base");
            return FpmServices.CreateApplyService().Apply(new ApplyRequest
            {
                PatchFilePath = packagePath,
                Manifest = manifest,
                Target = manifest.Target,
                Source = match,
                Mode = mode,
                OutputFolder = Folder,
                OutputFileName = manifest.Target.Output.FileName,
                Backup = false,
                ShowProgress = false,
            }).OutputAssetPath;
        }

        public void Dispose()
        {
            _assets.Dispose();
            var archive = Path.Combine(FpmPaths.ArchiveRoot, _id);
            if (Directory.Exists(archive)) Directory.Delete(archive, true);
            if (Directory.Exists(_buildFolder)) Directory.Delete(_buildFolder, true);
            if (Directory.Exists(_modifiedFolder)) Directory.Delete(_modifiedFolder, true);
            var store = FpmServices.Records;
            store.Reload();
            foreach (var r in store.Records.Where(r => r.PatchId == _id).ToList()) store.Remove(r);
        }
    }
}
