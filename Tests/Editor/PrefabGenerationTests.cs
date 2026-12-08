using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Syebun.FbxPatchManager.Applying;
using Syebun.FbxPatchManager.Core.Hashing;
using Syebun.FbxPatchManager.Core.Manifest;
using Syebun.FbxPatchManager.Prefabs;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Syebun.FbxPatchManager.Tests
{
    /// <summary>
    /// Prefab生成の結合テスト（内部設計書12章）。実データ（LocalFixtures.jsonのprefab）の元FBXから4種類の元Prefabを作り、
    /// 出力FBXのVariantになること、オーバーライドが残ること、名前変更の対応表が効くこと、元ファイルへの参照が残らないことを確かめる。
    /// </summary>
    public class PrefabGenerationTests
    {
        TestAssets _assets;
        string _original;
        string _output;
        // 元と出力の両方にある、オーバーライドを付けるレンダラー（ルートからのパス）。
        string _rendererPath;
        string _bonePath;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            var fixture = LocalFixtures.Prefab;
            if (fixture == null || !File.Exists(fixture.Original)) Assert.Ignore("prefab fixture not configured");
            var outputCase = LocalFixtures.Find(fixture.OutputCase);
            var built = outputCase == null ? null : LocalFixtures.OutputOf(outputCase);
            if (built == null) Assert.Ignore("output case not available: " + fixture.OutputCase);

            _assets = new TestAssets();
            _original = fixture.Original;
            _output = _assets.Path_("patched_output.fbx");
            ImporterSettingsCloner.WriteClonedMeta(_original, _output);
            File.Copy(built, FpmPathsFull(_output));
            AssetDatabase.ImportAsset(_output, ImportAssetOptions.ForceSynchronousImport);

            var originalModel = AssetDatabase.LoadAssetAtPath<GameObject>(_original);
            var outputModel = AssetDatabase.LoadAssetAtPath<GameObject>(_output);
            Assert.IsNotNull(outputModel, "output model");
            var smr = originalModel.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(r => HierarchyPaths.Find(outputModel.transform, HierarchyPaths.Of(r.transform, originalModel.transform)) != null);
            Assert.IsNotNull(smr, "a renderer that exists in both");
            _rendererPath = HierarchyPaths.Of(smr.transform, originalModel.transform);
            var bone = smr.rootBone != null ? smr.rootBone : originalModel.transform.GetChild(0);
            _bonePath = HierarchyPaths.Of(bone, originalModel.transform);
        }

        [OneTimeTearDown]
        public void OneTimeTearDown() => _assets?.Dispose();

        static string FpmPathsFull(string assetPath) => Services.FpmPaths.ToFull(assetPath);

        /// <summary>元FBXのインスタンスに、プロパティ変更・追加コンポーネント・追加オブジェクトのオーバーライドを付ける。</summary>
        void AddOverrides(GameObject fbxInstanceRoot)
        {
            var smr = HierarchyPaths.Find(fbxInstanceRoot.transform, _rendererPath).GetComponent<SkinnedMeshRenderer>();
            smr.updateWhenOffscreen = true;
            fbxInstanceRoot.AddComponent<BoxCollider>();
            var added = new GameObject("FPM_Added");
            added.transform.SetParent(HierarchyPaths.Find(fbxInstanceRoot.transform, _bonePath), false);
        }

        void AssertOverrides(GameObject generatedRoot, string fbxRootPath = "")
        {
            var fbxRoot = HierarchyPaths.Find(generatedRoot.transform, fbxRootPath);
            Assert.IsTrue(HierarchyPaths.Find(fbxRoot, _rendererPath).GetComponent<SkinnedMeshRenderer>().updateWhenOffscreen, "property override");
            Assert.IsNotNull(fbxRoot.GetComponent<BoxCollider>(), "added component");
            Assert.IsNotNull(HierarchyPaths.Find(fbxRoot, HierarchyPaths.Join(_bonePath, "FPM_Added")), "added object");
        }

        void AssertNoOriginalReference(string generatedPath)
        {
            var deps = AssetDatabase.GetDependencies(generatedPath, true);
            CollectionAssert.DoesNotContain(deps, _original, "dependency on the original");
            CollectionAssert.Contains(deps, _output, "dependency on the output");
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(generatedPath);
            CollectionAssert.IsEmpty(ReferenceRemapper.FindReferences(root, _original));
        }

        string SaveVariantOfOriginal(string name, Action<GameObject> edit)
        {
            using (var scene = new TemporaryScene())
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(_original), scene.Scene);
                edit(go);
                var path = _assets.Path_(name + ".prefab");
                PrefabUtility.SaveAsPrefabAsset(go, path);
                Object.DestroyImmediate(go);
                return path;
            }
        }

        PrefabGenerationRequest Request(params string[] sources)
        {
            var r = new PrefabGenerationRequest
            {
                OriginalAssetPath = _original,
                OutputAssetPath = _output,
                PatchName = "Test",
                ClearBlueprintId = true,
                FixBlendShapeIndices = true,
            };
            r.SourcePrefabPaths.AddRange(sources);
            return r;
        }

        static string Sha(string assetPath) => Sha256Hasher.ComputeFile(Services.FpmPaths.ToFull(assetPath));

        [Test]
        public void Variant_BecomesVariantOfOutput_KeepsOverrides()
        {
            var source = SaveVariantOfOriginal("Variant", AddOverrides);
            var before = Sha(source);
            var service = PrefabGenerationService.CreateDefault();
            Assert.AreEqual(PrefabKind.Variant, service.Classify(source, _original));

            var report = service.Generate(Request(source)).Single();
            Assert.IsTrue(report.Succeeded, report.Error);
            var generated = AssetDatabase.LoadAssetAtPath<GameObject>(report.GeneratedPrefabPath);
            Assert.AreEqual(PrefabAssetType.Variant, PrefabUtility.GetPrefabAssetType(generated));
            Assert.AreEqual(_output, AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(generated)));
            AssertOverrides(generated);
            AssertNoOriginalReference(report.GeneratedPrefabPath);
            Assert.AreEqual(before, Sha(source), "source prefab must not change");
            Assert.GreaterOrEqual(report.KeptPropertyOverrides, 1);
            Assert.AreEqual(1, report.KeptAddedComponents);
            Assert.AreEqual(1, report.KeptAddedObjects);
            Debug.Log("[FPM test] variant report\n" + report.ToText());
        }

        /// <summary>出力FBXとPrefabだけを指定して生成できる。元FBXはPrefabの参照から決まる（外部仕様書9.7）。</summary>
        [Test]
        public void Generator_FindsOriginalFromPrefab()
        {
            var source = SaveVariantOfOriginal("GenSource", AddOverrides);
            var model = new UI.PrefabGeneratorModel();
            Assert.AreEqual("prefabGen.needOutput", model.Problem);
            model.SetOutput(_output);
            Assert.IsNull(model.Record, "no apply record for a test output");
            Assert.AreEqual("prefabGen.needPrefab", model.Problem);

            Assert.IsFalse(model.AddSource(_output), "a model is not a source prefab");
            Assert.IsTrue(model.AddSource(source));
            var entry = model.Sources.Single();
            Assert.AreEqual(_original, entry.Original, "original FBX detected from the prefab");
            Assert.AreEqual(PrefabKind.Variant, entry.Kind);
            Assert.IsNull(model.Problem);

            var content = model.Generate();
            var report = content.Reports.Single();
            Assert.IsTrue(report.Succeeded, report.Error);
            Assert.AreEqual(_assets.Path_("GenSource_patched_output.prefab"), report.GeneratedPrefabPath, "default name rule without a patch");
            var generated = AssetDatabase.LoadAssetAtPath<GameObject>(report.GeneratedPrefabPath);
            Assert.AreEqual(_output, AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(generated)));
            AssertOverrides(generated);
            AssertNoOriginalReference(report.GeneratedPrefabPath);

            // 生成物は出力FBXしか参照していないため、元Prefabとしては使えない。
            Assert.IsFalse(model.AddSource(report.GeneratedPrefabPath));
        }

        [Test]
        public void MultiLevelVariant_FlattensOrKeepsChain()
        {
            var level1 = SaveVariantOfOriginal("Level1", AddOverrides);
            string level2;
            using (var scene = new TemporaryScene())
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(level1), scene.Scene);
                go.AddComponent<SphereCollider>();
                level2 = _assets.Path_("Level2.prefab");
                PrefabUtility.SaveAsPrefabAsset(go, level2);
                Object.DestroyImmediate(go);
            }
            var service = PrefabGenerationService.CreateDefault();

            // 既定：1段にまとめる
            var flat = service.Generate(Request(level2)).Single();
            Assert.IsTrue(flat.Succeeded, flat.Error);
            var flatRoot = AssetDatabase.LoadAssetAtPath<GameObject>(flat.GeneratedPrefabPath);
            Assert.AreEqual(_output, AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(flatRoot)));
            AssertOverrides(flatRoot);
            Assert.IsNotNull(flatRoot.GetComponent<SphereCollider>());
            AssertNoOriginalReference(flat.GeneratedPrefabPath);

            // 段の構成を保つ
            var request = Request(level2);
            request.KeepVariantChain = true;
            request.NameRule = "{SourcePrefab}_chain";
            var chained = service.Generate(request).Single();
            Assert.IsTrue(chained.Succeeded, chained.Error);
            Assert.AreEqual(1, chained.AdditionalGeneratedPaths.Count);
            var chainedRoot = AssetDatabase.LoadAssetAtPath<GameObject>(chained.GeneratedPrefabPath);
            var parent = PrefabUtility.GetCorrespondingObjectFromSource(chainedRoot);
            Assert.AreEqual(chained.AdditionalGeneratedPaths[0], AssetDatabase.GetAssetPath(parent));
            Assert.AreEqual(_output, AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(parent)));
            AssertOverrides(chainedRoot);
            Assert.IsNotNull(chainedRoot.GetComponent<SphereCollider>());
            Assert.IsNull(parent.GetComponent<SphereCollider>(), "level-2 override must stay on level 2");
            AssertNoOriginalReference(chained.GeneratedPrefabPath);
        }

        [Test]
        public void Nested_ReplacesNestedInstance()
        {
            string source;
            using (var scene = new TemporaryScene())
            {
                var root = new GameObject("NestedRoot");
                SceneManager.MoveGameObjectToScene(root, scene.Scene);
                var fbx = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(_original), scene.Scene);
                fbx.transform.SetParent(root.transform, false);
                AddOverrides(fbx);
                source = _assets.Path_("Nested.prefab");
                PrefabUtility.SaveAsPrefabAsset(root, source);
                Object.DestroyImmediate(root);
            }
            var before = Sha(source);
            var service = PrefabGenerationService.CreateDefault();
            Assert.AreEqual(PrefabKind.Nested, service.Classify(source, _original));

            var report = service.Generate(Request(source)).Single();
            Assert.IsTrue(report.Succeeded, report.Error);
            var generated = AssetDatabase.LoadAssetAtPath<GameObject>(report.GeneratedPrefabPath);
            Assert.AreEqual(PrefabAssetType.Regular, PrefabUtility.GetPrefabAssetType(generated));
            var nested = generated.transform.GetChild(0).gameObject;
            Assert.AreEqual(_output, AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(nested)));
            AssertOverrides(generated, nested.name);
            AssertNoOriginalReference(report.GeneratedPrefabPath);
            Assert.AreEqual(before, Sha(source));
        }

        [Test]
        public void Unpacked_RemapsSubAssets()
        {
            string source;
            using (var scene = new TemporaryScene())
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(_original), scene.Scene);
                PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                source = _assets.Path_("Unpacked.prefab");
                PrefabUtility.SaveAsPrefabAsset(go, source);
                Object.DestroyImmediate(go);
            }
            var service = PrefabGenerationService.CreateDefault();
            Assert.AreEqual(PrefabKind.Unpacked, service.Classify(source, _original));

            var report = service.Generate(Request(source)).Single();
            Assert.IsTrue(report.Succeeded, report.Error);
            Assert.Greater(report.RemappedReferences.Count, 0);
            var generated = AssetDatabase.LoadAssetAtPath<GameObject>(report.GeneratedPrefabPath);
            var smr = HierarchyPaths.Find(generated.transform, _rendererPath).GetComponent<SkinnedMeshRenderer>();
            Assert.AreEqual(_output, AssetDatabase.GetAssetPath(smr.sharedMesh));
            // Avatarは名前が違っても（ファイル名から作られる）型が1つずつなら対応する。
            var animator = generated.GetComponent<Animator>();
            if (animator != null && animator.avatar != null) Assert.AreEqual(_output, AssetDatabase.GetAssetPath(animator.avatar));
            Debug.Log("[FPM test] unpacked report\n" + report.ToText());
        }

        Material CreateMaterial(string name)
        {
            var path = _assets.Path_(name + ".mat");
            AssetDatabase.CreateAsset(new Material(Shader.Find("Standard")), path);
            return AssetDatabase.LoadAssetAtPath<Material>(path);
        }

        static MaterialReference Ref(Material m) => new MaterialReference
        {
            Guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(m)),
            Path = AssetDatabase.GetAssetPath(m),
            Name = m.name,
        };

        /// <summary>出力FBXにあり、元FBXにも同じパスである、_rendererPath以外のレンダラー（なければnull）。</summary>
        string OtherRendererPath()
        {
            var originalModel = AssetDatabase.LoadAssetAtPath<GameObject>(_original);
            var outputModel = AssetDatabase.LoadAssetAtPath<GameObject>(_output);
            return outputModel.GetComponentsInChildren<Renderer>(true)
                .Select(r => HierarchyPaths.Of(r.transform, outputModel.transform))
                .FirstOrDefault(p => p != _rendererPath && HierarchyPaths.Find(originalModel.transform, p) != null &&
                                     HierarchyPaths.Find(outputModel.transform, p).GetComponent<Renderer>().sharedMaterials.FirstOrDefault() != null);
        }

        /// <summary>
        /// 配布者のマテリアル指定（prefab.materialMap）。パスと番号・FBXのマテリアル名のどちらでも当たり、
        /// 利用者が元Prefabで変えていたスロットは変えない。当たらない行はレポートに載る。
        /// </summary>
        [Test]
        public void MaterialMap_AssignsAndKeepsUserChanges()
        {
            var other = OtherRendererPath();
            if (other == null) Assert.Ignore("needs two renderers with materials");
            var user = CreateMaterial("FPM_User");
            var byPath = CreateMaterial("FPM_ByPath");
            var byName = CreateMaterial("FPM_ByName");
            var outputModel = AssetDatabase.LoadAssetAtPath<GameObject>(_output);
            var otherDefault = HierarchyPaths.Find(outputModel.transform, other).GetComponent<Renderer>().sharedMaterials[0];

            var source = SaveVariantOfOriginal("Materials", go =>
            {
                var r = HierarchyPaths.Find(go.transform, _rendererPath).GetComponent<Renderer>();
                var mats = r.sharedMaterials;
                mats[0] = user;
                r.sharedMaterials = mats;
            });
            var request = Request(source);
            request.MaterialMap.Add(new MaterialAssignment { RendererPath = _rendererPath, Slot = 0, Material = Ref(byPath) });
            request.MaterialMap.Add(new MaterialAssignment { RendererPath = other, SourceMaterial = otherDefault.name, Material = new MaterialReference { Path = AssetDatabase.GetAssetPath(byName) } });
            request.MaterialMap.Add(new MaterialAssignment { RendererPath = "FPM/NoSuchRenderer", Material = Ref(byPath) });

            var report = PrefabGenerationService.CreateDefault().Generate(request).Single();
            Assert.IsTrue(report.Succeeded, report.Error);
            var generated = AssetDatabase.LoadAssetAtPath<GameObject>(report.GeneratedPrefabPath);
            Assert.AreEqual(user, HierarchyPaths.Find(generated.transform, _rendererPath).GetComponent<Renderer>().sharedMaterials[0], "user's change is kept");
            var otherMaterials = HierarchyPaths.Find(generated.transform, other).GetComponent<Renderer>().sharedMaterials;
            Assert.AreEqual(byName, otherMaterials[0], "assigned by FBX material name");
            Assert.IsTrue(report.Notes.Any(n => n.Contains("FPM_ByPath") && n.Contains(_rendererPath)), "kept note");
            Assert.IsTrue(report.Notes.Any(n => n.Contains("FPM/NoSuchRenderer")), "unmatched note");
            AssertNoOriginalReference(report.GeneratedPrefabPath);
            Debug.Log("[FPM test] material report\n" + report.ToText());
        }

        /// <summary>
        /// 上書き適用のマテリアル差し替え（OverwriteMaterialService）。元のPrefabを書き換え、利用者が変えていたスロットは残し、
        /// 元に戻すでPrefabが差し替え前に戻る。差し替え後に変えられたPrefabは戻さない。
        /// </summary>
        [Test]
        public void OverwriteMaterials_AssignsInPlaceAndRestores()
        {
            var other = OtherRendererPath();
            if (other == null) Assert.Ignore("needs two renderers with materials");
            const string patchId = "fpm-test-overwrite-materials";
            var backupDir = Path.Combine(Services.FpmPaths.BackupRoot, patchId);
            try
            {
                // 上書きされる元FBX（テスト用の複製）と、それを参照するPrefab。
                var fbx = _assets.Path_("overwrite_target.fbx");
                ImporterSettingsCloner.WriteClonedMeta(_original, fbx);
                File.Copy(FpmPathsFull(_original), FpmPathsFull(fbx));
                AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceSynchronousImport);
                var user = CreateMaterial("FPM_OwUser");
                var assigned = CreateMaterial("FPM_OwAssigned");
                string MakeVariant(string name, bool userChange)
                {
                    using (var scene = new TemporaryScene())
                    {
                        var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(fbx), scene.Scene);
                        if (userChange)
                        {
                            var r = HierarchyPaths.Find(go.transform, _rendererPath).GetComponent<Renderer>();
                            var mats = r.sharedMaterials;
                            mats[0] = user;
                            r.sharedMaterials = mats;
                        }
                        var path = _assets.Path_(name + ".prefab");
                        PrefabUtility.SaveAsPrefabAsset(go, path);
                        Object.DestroyImmediate(go);
                        return path;
                    }
                }
                var prefab = MakeVariant("OwVariant", true);
                var later = MakeVariant("OwLater", false);
                var map = new[]
                {
                    new MaterialAssignment { RendererPath = _rendererPath, Slot = 0, Material = Ref(assigned) },
                    new MaterialAssignment { RendererPath = other, Slot = 0, Material = Ref(assigned) },
                };

                var snapshot = OverwriteMaterialService.Prepare(fbx, new[] { prefab, later });
                File.Copy(FpmPathsFull(_output), FpmPathsFull(fbx), true);
                AssetDatabase.ImportAsset(fbx, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                var result = OverwriteMaterialService.Apply(snapshot, new PatchManifest { Id = patchId }, map, null);

                Assert.AreEqual(2, result.Backups.Count, "both prefabs changed");
                Assert.IsTrue(result.Reports.All(r => r.Succeeded), string.Join("\n", result.Reports.Select(r => r.ToText())));
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(prefab);
                Assert.AreEqual(user, HierarchyPaths.Find(root.transform, _rendererPath).GetComponent<Renderer>().sharedMaterials[0], "user's change is kept");
                Assert.AreEqual(assigned, HierarchyPaths.Find(root.transform, other).GetComponent<Renderer>().sharedMaterials[0], "assigned");
                Debug.Log("[FPM test] overwrite material report\n" + string.Join("\n", result.Reports.Select(r => r.ToText())));

                // 片方は差し替えた後で変える → 元に戻すで戻さない。
                var laterRoot = PrefabUtility.LoadPrefabContents(later);
                laterRoot.AddComponent<BoxCollider>();
                PrefabUtility.SaveAsPrefabAsset(laterRoot, later);
                PrefabUtility.UnloadPrefabContents(laterRoot);

                var skipped = OverwriteMaterialService.Restore(result.Backups);
                CollectionAssert.AreEqual(new[] { later }, skipped);
                root = AssetDatabase.LoadAssetAtPath<GameObject>(prefab);
                var outputDefault = HierarchyPaths.Find(AssetDatabase.LoadAssetAtPath<GameObject>(fbx).transform, other).GetComponent<Renderer>().sharedMaterials[0];
                Assert.AreEqual(outputDefault, HierarchyPaths.Find(root.transform, other).GetComponent<Renderer>().sharedMaterials[0], "restored");
                Assert.AreEqual(user, HierarchyPaths.Find(root.transform, _rendererPath).GetComponent<Renderer>().sharedMaterials[0]);
                Assert.AreEqual(assigned, HierarchyPaths.Find(AssetDatabase.LoadAssetAtPath<GameObject>(later).transform, other).GetComponent<Renderer>().sharedMaterials[0], "not restored");
            }
            finally
            {
                if (Directory.Exists(backupDir)) Directory.Delete(backupDir, true);
            }
        }

        /// <summary>指定のマテリアルがプロジェクトになければ、スロットは変えずにW08を出す。</summary>
        [Test]
        public void MaterialMap_MissingMaterialWarns()
        {
            var source = SaveVariantOfOriginal("MissingMaterial", go => { });
            var request = Request(source);
            request.MaterialMap.Add(new MaterialAssignment
            {
                RendererPath = _rendererPath,
                Slot = 0,
                Material = new MaterialReference { Guid = "0123456789abcdef0123456789abcdef", Path = "Assets/FPM_NoSuch/none.mat", Name = "FPM_NoSuchMaterial_xyz" },
            });
            var expected = AssetDatabase.LoadAssetAtPath<GameObject>(_output);
            var before = HierarchyPaths.Find(expected.transform, _rendererPath).GetComponent<Renderer>().sharedMaterials[0];
            var report = PrefabGenerationService.CreateDefault().Generate(request).Single();
            Assert.IsTrue(report.Succeeded, report.Error);
            Assert.IsTrue(report.Warnings.Any(w => w.Code == Core.FpmWarningCode.W08MaterialNotFound), "W08");
            var generated = AssetDatabase.LoadAssetAtPath<GameObject>(report.GeneratedPrefabPath);
            Assert.AreEqual(before, HierarchyPaths.Find(generated.transform, _rendererPath).GetComponent<Renderer>().sharedMaterials[0]);
        }

        [Test]
        public void RenameMap_IsAppliedBeforeMatching()
        {
            // 対応表で付けた新しい名前は出力にないため、そのオブジェクトへのオーバーライドは対応先がなくなる。
            // 対応表が照合の前に効いていることを、この差で確かめる。
            var source = SaveVariantOfOriginal("Renamed", AddOverrides);
            var request = Request(source);
            request.RenameMap.Add(new RenameEntry { From = _rendererPath, To = _rendererPath + "_renamed" });
            var report = PrefabGenerationService.CreateDefault().Generate(request).Single();
            Assert.IsTrue(report.Succeeded, report.Error);
            Assert.IsTrue(report.Notes.Any(n => n.Contains(_rendererPath + "_renamed")), "rename note");
            Assert.IsTrue(report.LostOverrides.Any(l => l.Contains("m_UpdateWhenOffscreen")), "override on the renamed object has no match");
            var generated = AssetDatabase.LoadAssetAtPath<GameObject>(report.GeneratedPrefabPath);
            var renamed = HierarchyPaths.Find(generated.transform, _rendererPath + "_renamed");
            var original = HierarchyPaths.Find(generated.transform, _rendererPath);
            Assert.IsTrue(renamed != null || original == null || !original.GetComponent<SkinnedMeshRenderer>().updateWhenOffscreen,
                "the renamed object must not be matched to the old name");
            Assert.IsTrue(report.Warnings.Any(w => w.Code == Core.FpmWarningCode.W05LostOverride), "W05");
            // 対応先のないオーバーライドは取り除かれ、元ファイルへの参照は残らない。
            AssertNoOriginalReference(report.GeneratedPrefabPath);
        }

        [Test]
        public void SameName_IsNotOverwrittenUnlessAllowed()
        {
            var source = SaveVariantOfOriginal("Twice", AddOverrides);
            var service = PrefabGenerationService.CreateDefault();
            var first = service.Generate(Request(source)).Single();
            var second = service.Generate(Request(source)).Single();
            Assert.AreNotEqual(first.GeneratedPrefabPath, second.GeneratedPrefabPath, "unrelated same name gets a new name");

            var again = Request(source);
            again.OverwritablePaths.Add(first.GeneratedPrefabPath);
            var guid = AssetDatabase.AssetPathToGUID(first.GeneratedPrefabPath);
            var third = service.Generate(again).Single();
            Assert.AreEqual(first.GeneratedPrefabPath, third.GeneratedPrefabPath);
            Assert.AreEqual(guid, AssetDatabase.AssetPathToGUID(third.GeneratedPrefabPath), "overwrite keeps the GUID");
        }
    }
}
