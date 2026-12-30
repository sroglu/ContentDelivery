using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.U2D;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Editor;
using PFound.ContentDelivery.Transport;
using Object = UnityEngine.Object;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// What an app finds in the finished bundles where sharing could cost it something: files that lead from one bundle to the
    /// next, an app in the store while the server has a new release, a sprite atlas, scripts out of a dll, a whole app build.
    /// </summary>
    public sealed class SharedPackAppTests : SmallContent
    {
        [OneTimeSetUp]
        public void MakeFiles()
        {
            MakeShader("Painted");
            foreach (string name in new[] { "bark", "sail", "rope" })
            {
                MakePicture(name);
                MakeMaterial(name, Load<Shader>("Painted.shader"), Load<Texture2D>(name + ".png"));
            }
            MakePrefab("tree", "bark");
            MakePrefab("boat", "bark", "sail", "rope");
            MakePrefab("hut", "sail", "rope");
        }

        // ----- from one bundle to the next -----

        // Something with a script and a material of Unity. It can hold on to another prefab.
        private static void FillPart(GameObject part, string held)
        {
            part.AddComponent<ContentDeliveryRuntime>(); // any script will do, it does not run here
            part.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Material.mat");
            if (held != "") part.AddComponent<Animation>().clip = MakeClip($"{part.name}_to_{held}", Load<GameObject>(held + ".prefab"));
        }

        private static void MakePart(string name, string held = "") => MakePrefab(name, part => FillPart(part, held));

        // Goes from a part to the one it holds, and so on. Every one on the way has to be whole.
        private static async UniTask<string> WayFrom(RemoteBundleAssetSource source, string address)
        {
            var seen = new List<string>();
            var part = await source.LoadAsync<GameObject>(address);
            while (!seen.Contains(part.name))
            {
                seen.Add(part.name);
                Assert.IsTrue(part.GetComponent<ContentDeliveryRuntime>(), $"{part.name} has its script");
                Assert.IsTrue(part.GetComponent<MeshRenderer>().sharedMaterial, $"{part.name} has its material");
                Assert.AreEqual("Standard", part.GetComponent<MeshRenderer>().sharedMaterial.shader.name);
                if (part.TryGetComponent<Animation>(out var holder)) part = (GameObject)holder.clip.events[0].objectReferenceParameter;
            }
            source.Release(address);
            return string.Join(" ", seen);
        }

        [UnityTest]
        public IEnumerator FilesThatLeadToOtherBundles_KeepTheirScriptsAndPartsOfUnity() => UniTask.ToCoroutine(async () =>
        {
            // The oak has the raft, which has an address elsewhere, and the raft has the rope. The rope is common.
            MakePart("rope");
            MakePart("raft", "rope");
            MakePart("pier", "rope");
            MakePart("oak", "raft");
            var source = App(Build(BundleCompression.None, Group("forest", "oak.prefab"), Group("seaside", "raft.prefab"), Group("village", "pier.prefab")));
            Assert.AreEqual("oak raft rope", await WayFrom(source, "oak"));
            Assert.AreEqual("raft rope", await WayFrom(source, "raft"));
            Assert.AreEqual("pier rope", await WayFrom(source, "pier"));

            // Three common rooms, each with a door to the next one, the last one to the first.
            foreach (string room in new[] { "hall", "cellar", "attic" }) MakePart(room);
            MakePart("hall", "cellar");
            MakePart("cellar", "attic");
            MakePart("attic", "hall");
            MakePart("inn", "hall");
            MakePart("mill", "hall");
            source = App(Build(BundleCompression.None, Group("forest", "inn.prefab"), Group("seaside", "mill.prefab")));
            Assert.AreEqual("inn hall cellar attic", await WayFrom(source, "inn"));
            Assert.AreEqual("mill hall cellar attic", await WayFrom(source, "mill"));
        });

        [Test]
        public void SceneThatLeadsToOtherBundles_KeepsItsScriptsAndPartsOfUnity()
        {
            MakePart("anchor");
            MakePart("ship", "anchor");
            MakePart("dock", "anchor");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            FillPart(new GameObject("harbour"), "ship");
            EditorSceneManager.SaveScene(scene, Folder + "/harbour.unity");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);

            var layout = Build(BundleCompression.None,
                Group("places", "harbour.unity"), Group("seaside", "ship.prefab"), Group("village", "dock.prefab")).Layout;
            string script = AssetDatabase.GetAssetPath(
                MonoScript.FromMonoBehaviour(Load<GameObject>("ship.prefab").GetComponent<ContentDeliveryRuntime>()));
            CollectionAssert.IsSubsetOf(new[] { script, "Material 'Default-Material' of Unity" }, Bundle(layout, "places").Files.Select(f => f.Path),
                "in the scene itself, because the bundles that it opens before are not asked for what they only lead to");
        }

        // ----- many at once -----

        [UnityTest]
        public IEnumerator ManyBundlesAtOnce_ShareOneOpening(
            [Values(BundleCompression.None, BundleCompression.Lzma)] BundleCompression compression, [Values] bool duringAPreload) => UniTask.ToCoroutine(async () =>
        {
            // Every icon is a bundle of its own, and all of them need the rope in the shared one.
            string[] icons = Enumerable.Range(1, 10).Select(i => "icon" + i).ToArray();
            foreach (string icon in icons) MakePrefab(icon, "rope");
            var group = Group("icons", icons.Select(i => i + ".prefab").ToArray());
            group.Packing = BundlePackingMode.PackSeparately;
            var report = Build(compression, group);
            Assert.AreEqual(11, report.BundleCount);

            string cache = Path.Combine(Root, "cache", $"{compression}{duringAPreload}");
            for (int start = 1; start <= 2; start++) // the second start finds every bundle in the cache
            {
                var source = App(report, cache: cache);
                var preload = duringAPreload ? source.PreloadAsync(AssetPhase.Deferred) : UniTask.FromResult(new SchedulerResult());
                var loaded = await UniTask.WhenAll(icons.Select(icon => source.LoadAsync<GameObject>(icon)));
                await preload;

                var ropes = loaded.Select(icon => icon.GetComponent<MeshRenderer>().sharedMaterial).Distinct().ToList();
                Assert.AreEqual("rope", ropes.Single().mainTexture.name, $"start {start}: all have the same rope, with its picture");
                foreach (string icon in icons) source.Release(icon);
                Assert.IsEmpty(source.SnapshotBundleRows(), $"start {start}: nothing stays open");
            }
        });

        // ----- an app in the store -----

        // The start is in the app, the rest comes from the server. Start and seaside share the bark. Seaside and village share the
        // rope, and the sail, whose picture has an address in a group of its own.
        private static AssetGroup[] Start_Seaside_Village_Cards() => new[]
        {
            LocalGroup("start", "tree.prefab"), Group("seaside", "boat.prefab"), Group("village", "hut.prefab"), Group("cards", "sail.png"),
        };

        private static async UniTask<string> PaintOf(RemoteBundleAssetSource source, string address)
        {
            var materials = (await source.LoadAsync<GameObject>(address)).GetComponent<MeshRenderer>().sharedMaterials;
            string paint = string.Join(" ", materials.Select(m => $"{m.mainTexture.name}*{m.mainTextureScale.x}"));
            source.Release(address);
            return paint;
        }

        [UnityTest]
        public IEnumerator AppInTheStore_TakesTheNextReleaseOfTheServer_AndItsOwnContentNeedsNoServer() => UniTask.ToCoroutine(async () =>
        {
            var first = Build(BundleCompression.Lzma, Start_Seaside_Village_Cards());
            var app = Installed(first);
            Assert.AreEqual("bark*1", await PaintOf(App(first, app, server: Path.Combine(Root, "no_server")), "tree"));

            // Only what the groups of the server share changes, and there is no new app.
            Change(2);
            try
            {
                var second = Build(BundleCompression.Lzma, Start_Seaside_Village_Cards());
                CollectionAssert.AreEqual(new[] { "cards", "shared" }, second.Bundles.Where(b => first.Bundles.All(f => f.Hash != b.Hash)).Select(b => b.Name));
                var source = App(second, app);
                Assert.AreEqual("bark*1", await PaintOf(source, "tree"));
                Assert.AreEqual("bark*1 sail*2 rope*2", await PaintOf(source, "boat"));
                Assert.AreEqual("sail*2 rope*2", await PaintOf(source, "hut"));
            }
            finally { Change(1); }

            void Change(int scale)
            {
                foreach (string file in new[] { "sail.mat", "rope.mat" }) Load<Material>(file).mainTextureScale = new Vector2(scale, scale);
                AssetDatabase.SaveAssets();
            }
        });

        // ----- the app build -----

        // Earlier versions of the library put the Local bundles right into their folder, and once more into a package for each
        // platform beside it.
        private static readonly string[] s_ofEarlierVersions =
        {
            "PFoundContent/00aa",
            "AssetBundles/Android/00bb", "AssetBundles/Android/embedded-catalog-pointer.txt",
            "AssetBundles/StandaloneOSX/00cc", "AssetBundles/StandaloneOSX/embedded-catalog-pointer.txt",
        };

        private static readonly string[] s_ofOthers = { "PFoundContent/AssetBundles/AnotherPlatform/00dd.bundle", "AssetBundles/OfAnotherTool/pack" };

        private static string InTheApp(string path) => Path.Combine(Application.streamingAssetsPath, path);

        private static void Lay(IEnumerable<string> files)
        {
            foreach (string file in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(InTheApp(file)));
                File.WriteAllText(InTheApp(file), "an empty folder would not do, Unity itself deletes one whose .meta is gone");
            }
            AssetDatabase.Refresh(); // makes the .meta files
        }

        private static void AssertOnlyOthersAreLeft()
        {
            foreach (string file in s_ofEarlierVersions)
                Assert.IsFalse(File.Exists(InTheApp(file)), file + " would ship as well, and nobody opens it");
            foreach (string platform in new[] { "Android", "StandaloneOSX" })
                Assert.IsFalse(File.Exists(InTheApp($"AssetBundles/{platform}.meta")), "Unity makes a folder again when it finds this");
            foreach (string file in s_ofOthers) Assert.IsTrue(File.Exists(InTheApp(file)), file + " belongs to somebody else");
        }

        [UnityTest]
        public IEnumerator AppBuild_LeavesInTheAppWhatItNeeds([Values] bool isOffline) => UniTask.ToCoroutine(async () =>
        {
            var config = MakeConfig("config" + isOffline, isOffline);
            using (PutContentOfTheGameAside())
            {
                Lay(s_ofEarlierVersions.Concat(s_ofOthers));
                var report = CatalogEditorBuildRunner.Build(config, Start_Seaside_Village_Cards());
                AssertOnlyOthersAreLeft();

                var catalog = (await EmbeddedCatalogReader.TryReadEmbeddedCatalogAsync()).Catalog;
                string downloads = Path.Combine(Root, "downloads_of_app_build" + isOffline);
                var source = await ContentDeliveryBootstrap.InitializeAsync(
                    isOffline ? "" : new Uri(report.PublishDirectory).AbsoluteUri, cacheDirectory: downloads);
                Assert.AreEqual("bark*1", await PaintOf(source, "tree"));
                Assert.AreEqual("bark*1 sail*1 rope*1", await PaintOf(source, "boat"));
                Assert.AreEqual("sail*1 rope*1", await PaintOf(source, "hut"));
                Assert.AreEqual(!isOffline, Directory.Exists(downloads), "an app with everything inside writes nothing");

                // The same bundles for both, so an app without a server can have the files of one with a server.
                Assert.AreEqual("cards, seaside, shared, shared_local, start, village", Names(report.Layout));
                string inside = isOffline ? "cards, seaside, shared, shared_local, start, village" : "shared_local, start";
                Assert.AreEqual(inside, string.Join(", ", catalog.AllBundles.Where(b => b.Local).Select(b => b.Name)));
                Assert.AreEqual(inside, string.Join(", ", report.Layout.Bundles.Where(b => b.Local).Select(b => b.Name)));
                Assert.AreEqual(isOffline, File.ReadAllText(report.LayoutTextFile).Contains(", Remote 0.0 KB.\n"), "the list tells how large the app gets");
                if (isOffline) CollectionAssert.IsEmpty(Directory.GetFiles(report.PublishDirectory), "there is nothing to publish");
            }
        });

        [Test]
        public void ClearingThePackageOfAPlatform_AlsoTakesWhatEarlierVersionsLeft()
        {
            using (PutContentOfTheGameAside())
            {
                CatalogEditorBuildRunner.ClearEmbedded("Android"); // a project in which nobody has built yet
                Lay(s_ofEarlierVersions.Concat(s_ofOthers).Append("PFoundContent/AssetBundles/Android/00ee.bundle"));
                CatalogEditorBuildRunner.ClearEmbedded("Android");
                Assert.IsFalse(Directory.Exists(ContentPlatform.GetEmbeddedAssetBundlePath("Android")));
                AssertOnlyOthersAreLeft();
            }
        }

        // All of them build into the same folder, and all that lies in publish/ is uploaded.
        [Test]
        public void EachBuild_PublishesItselfAndNothingOfTheOneBefore()
        {
            var config = MakeConfig("config_of_three_builds", isOffline: false);
            using (PutContentOfTheGameAside())
            {
                AssertPublishes("first", Start_Seaside_Village_Cards());
                AssertPublishes("second", LocalGroup("start", "tree.prefab"), Group("village", "hut.prefab"));
                config.OfflineBuild = true;
                AssertPublishes("offline", Start_Seaside_Village_Cards());
            }

            void AssertPublishes(string build, params AssetGroup[] groups)
            {
                var report = CatalogEditorBuildRunner.Build(config, groups);
                string server = Path.Combine(Root, "server_of_the_" + build);
                Directory.CreateDirectory(server);
                CdnUpload.UploadPublishDirectoryAsync(new DirectoryUploader(server), report.PublishDirectory).GetAwaiter().GetResult();
                foreach (string folder in new[] { report.PublishDirectory, server })
                {
                    string[] files = Directory.GetFiles(folder).Select(Path.GetFileName).ToArray();
                    if (config.OfflineBuild)
                    {
                        CollectionAssert.IsEmpty(files, build);
                        continue;
                    }
                    CollectionAssert.AreEquivalent(report.Bundles.Select(b => b.Hash), files.Where(AssetBundleLayout.IsShippableBundle), build);
                    string inside = File.ReadAllText(Path.Combine(ContentPlatform.GetEmbeddedAssetBundlePath(), AssetBundleLayout.EmbeddedCatalogPointerFileName));
                    Assert.AreEqual(inside, files.Single(f => f.EndsWith(".lzma")), build);
                }
            }
        }

        // ----- files of special kinds -----

        [UnityTest]
        public IEnumerator DrawingOfAnAtlas_ComesOutOfTheAtlas_WhenThatHasAnAddress() => UniTask.ToCoroutine(async () =>
        {
            var before = EditorSettings.spritePackerMode;
            EditorSettings.spritePackerMode = SpritePackerMode.AlwaysOnAtlas;
            try
            {
                foreach (string name in new[] { "coin", "gem" }) MakeSprite(name);
                var atlas = new SpriteAtlas(); // as Unity makes it: "Include in Build" is on
                atlas.Add(new Object[] { Load<Texture2D>("coin.png"), Load<Texture2D>("gem.png") });
                AssetDatabase.CreateAsset(atlas, Folder + "/ui.spriteatlas");
                foreach (string name in new[] { "shop", "chest" })
                    MakePrefab(name, o => o.AddComponent<SpriteRenderer>().sprite = Load<Sprite>("coin.png"));

                // The atlas needs its drawings, and a drawing needs its atlas. So the coin cannot lie apart from it.
                var report = Build(BundleCompression.None, Group("town", "shop.prefab"), Group("cave", "chest.prefab"), Group("ui", "ui.spriteatlas"));
                Assert.AreEqual("cave, town, ui", Names(report.Layout));
                Assert.AreEqual("ui", report.Layout.BundleOf(Folder + "/coin.png"));

                var source = App(report);
                var shop = await source.LoadAsync<GameObject>("shop");
                var chest = await source.LoadAsync<GameObject>("chest");
                var coin = shop.GetComponent<SpriteRenderer>().sprite;
                Assert.AreEqual("coin", coin.name);
                Assert.AreSame(coin, chest.GetComponent<SpriteRenderer>().sprite);
                Assert.IsTrue((await source.LoadAsync<SpriteAtlas>("ui")).CanBindTo(coin), "a running app draws it from the picture of the atlas");
                foreach (string address in new[] { "shop", "chest", "ui" }) source.Release(address);
            }
            finally
            {
                EditorSettings.spritePackerMode = before;
                AssetDatabase.SaveAssets();
            }
        });

        [UnityTest]
        public IEnumerator ScriptOutOfADll_LiesBesideEveryFileThatNeedsIt() => UniTask.ToCoroutine(async () =>
        {
            // The inspectors of this module need Odin, so every project has this type.
            var type = Type.GetType("Sirenix.Serialization.GlobalSerializationConfig, Sirenix.Serialization.Config", throwOnError: true);
            foreach (string name in new[] { "spring", "autumn" })
                AssetDatabase.CreateAsset(ScriptableObject.CreateInstance(type), $"{Folder}/{name}.asset");
            string dll = AssetDatabase.GetAssetPath(MonoScript.FromScriptableObject(Load<ScriptableObject>("spring.asset")));
            StringAssert.EndsWith(".dll", dll);

            var report = Build(BundleCompression.None, Group("one", "spring.asset"), Group("two", "autumn.asset"));
            CollectionAssert.AreEqual(new[] { "one", "two" }, report.Layout.Copies.Single(c => c.Name == dll).Bundles);
            var source = App(report);
            foreach (string name in new[] { "spring", "autumn" })
            {
                Assert.IsInstanceOf(type, await source.LoadAsync<ScriptableObject>(name), name);
                source.Release(name);
            }

            var tools = Group("tools");
            tools.Entries.Add(new AssetEntry { Asset = AssetDatabase.LoadMainAssetAtPath(dll), Address = "tool" });
            StringAssert.Contains($"{dll} is a script, a folder or a part of Unity", StopOf(tools));
        });

        [Test]
        public void EntryWithNothingForAnApp_StopsTheBuild()
        {
            foreach (string file in new[] { "notes.foo", "part.cginc" })
            {
                File.WriteAllText($"{Folder}/{file}", "// nothing");
                AssetDatabase.ImportAsset($"{Folder}/{file}");
            }
            AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<AssetGroup>(), Folder + "/list.asset"); // its script is only for the editor

            string message = StopOf(Group("forest", "tree.prefab", "notes.foo", "part.cginc", "list.asset"));
            foreach (string file in new[] { "notes.foo", "part.cginc", "list.asset" })
                StringAssert.Contains($"- Group 'forest': {Folder}/{file} has nothing in it that an app can load. Delete the entry.", message);
            StringAssert.DoesNotContain("tree", message);
        }
    }
}
