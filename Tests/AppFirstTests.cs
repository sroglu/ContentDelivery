using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Editor;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// The way of real bundles: from the build into the app and onto the server, and from there to whoever loads them. An app
    /// looks inside of itself first, then among its downloads, then on the server.
    /// </summary>
    public sealed class AppFirstTests : SmallContent
    {
        [OneTimeSetUp]
        public void MakeFiles()
        {
            MakeShader("Painted");
            foreach (string name in new[] { "bark", "sail", "roof" })
            {
                MakePicture(name);
                MakeMaterial(name, Load<Shader>("Painted.shader"), Load<Texture2D>(name + ".png"));
            }
            MakePrefab("tree", "bark");
            MakePrefab("boat", "sail");
            MakePrefab("hut", "roof");
        }

        [TearDown]
        public void ForgetTheApp()
        {
            // The start of an app registers its source and the hook for atlases, and both would stay for the other tests.
            AssetManager.ResetForTests();
            SpriteAtlasBinder.Disable();
        }

        private static string[] NamesIn(string folder) =>
            Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        private static string PictureOf(GameObject prefab)
        {
            var material = prefab.GetComponent<MeshRenderer>().sharedMaterial;
            return $"{material.mainTexture.name}*{material.mainTextureScale.x}";
        }

        [Test]
        public void ABuild_WritesNothingIntoTheProject_AndSaysHowLargeAndHowGenuineItIs()
        {
            string[] InTheProject() => Directory.Exists(Application.streamingAssetsPath) ? NamesIn(Application.streamingAssetsPath) : Array.Empty<string>();
            string[] before = InTheProject();
            var report = Build(BundleCompression.Lzma, LocalGroup("forest", "tree.prefab"), Group("seaside", "boat.prefab"));
            CollectionAssert.AreEqual(before, InTheProject(), "what lies there ships, and only the package belongs there");

            var catalog = CatalogJson.Parse(report.CatalogJson);
            var local = catalog.AllBundles.Where(b => b.Local).ToList();
            CollectionAssert.AreEquivalent(local.Select(b => b.Hash + ".bundle"), NamesIn(report.AppDirectory));
            CollectionAssert.AreEquivalent(catalog.AllBundles.Select(b => b.Hash), NamesIn(report.PublishDirectory), "every one, also the Local ones");

            Assert.AreEqual("forest None, seaside Lzma, shared_local None", string.Join(", ", report.Bundles.Select(b => $"{b.Name} {b.Compression}")));
            foreach (var bundle in catalog.AllBundles)
                Assert.AreEqual(new FileInfo(Path.Combine(report.PublishDirectory, bundle.Hash)).Length, bundle.SizeBytes, "what a download of it brings");
            foreach (var bundle in local)
                FileAssert.AreEqual(Path.Combine(report.PublishDirectory, bundle.Hash), Path.Combine(report.AppDirectory, bundle.Hash + ".bundle"));
            Assert.AreEqual(Catalog.ComputeContentHash(catalog.AllBundles.Select(b => b.Hash), new XxHash3ContentHasher()), catalog.ContentHash, "what the app compares");
        }

        [UnityTest]
        public IEnumerator WhatTheAppHasInside_IsOpenedThere_AndNothingIsWritten() => UniTask.ToCoroutine(async () =>
        {
            var report = Build(BundleCompression.Lzma, LocalGroup("forest", "tree.prefab"), LocalGroup("seaside", "boat.prefab"));
            var app = Installed(report);
            foreach (var bundle in app.Catalog.AllBundles) bundle.SizeBytes += 1000; // to see who is asked for the size
            string downloads = Path.Combine(Root, "downloads_of_nobody");
            var source = App(report, app, server: Path.Combine(Root, "no_server"), cache: downloads);

            var preload = await source.PreloadAsync(AssetPhase.Deferred);
            Assert.AreEqual(0, preload.Succeeded + preload.Failed, "there is nothing to load before");
            Assert.AreEqual("bark*1", PictureOf(await source.LoadAsync<GameObject>("tree")));
            Assert.AreEqual("sail*1", PictureOf(await source.LoadAsync<GameObject>("boat")));

            var open = source.SnapshotBundleRows();
            Assert.AreEqual("forest, seaside, shared_local", string.Join(", ", open.Select(row => row.Name).OrderBy(name => name)));
            foreach (var row in open)
                Assert.AreEqual(new FileInfo(Path.Combine(app.Folder, row.Hash + ".bundle")).Length + 1000, row.SizeOnDisk,
                    "the catalog says it, in the package of an Android app .NET finds no file");
            foreach (string address in new[] { "tree", "boat" }) source.Release(address);
            Assert.IsFalse(Directory.Exists(downloads), "not even a folder");
        });

        [UnityTest]
        public IEnumerator ADamagedApp_SaysSo_AndNothingInItIsDeleted([Values] bool isThere) => UniTask.ToCoroutine(async () =>
        {
            var report = Build(BundleCompression.None, LocalGroup("forest", "tree.prefab"));
            var app = Installed(report);
            string file = Directory.GetFiles(app.Folder).Single(), downloads = Path.Combine(Root, "downloads_of_a_damaged_app");
            if (isThere) File.WriteAllText(file, "this is no bundle"); else File.Delete(file);
            var source = App(report, app, cache: downloads);

            using var log = new HeardInTheLog(); // Unity writes a line of its own, a moment before ours or after it
            try
            {
                await source.LoadAsync<GameObject>("tree");
                Assert.Fail("it did not fail");
            }
            catch (ContentDeliveryException error)
            {
                StringAssert.Contains($"'forest' at '{file}'", error.Message);
                StringAssert.Contains("The app itself is damaged", error.Message);
                Assert.IsFalse(error.Retryable, "the next request finds the same file");
            }
            Assert.AreEqual(isThere, File.Exists(file), "it stays");
            Assert.IsFalse(Directory.Exists(downloads), "and nothing is written");
            string word = $"[ContentDelivery] The bundle 'forest' did not come. Its place on this device is '{file}'.";
            Assert.AreEqual(1, log.Texts.Count(text => text.StartsWith(word, System.StringComparison.Ordinal)), string.Join("\n", log.Texts));
            await UniTask.Yield(); // for the line of Unity
        });

        // Unity opens no bundle twice, and none beside another one with the same name. Then it gives nothing, as for a damaged file.
        [UnityTest]
        public IEnumerator AWholeBundleOfTheApp_IsNotCalledDamaged_WhenSomebodyHasItOpen() => UniTask.ToCoroutine(async () =>
        {
            LogAssert.ignoreFailingMessages = true; // Unity says why in the log, and this is about our own error
            var yesterday = Build(BundleCompression.None, LocalGroup("forest", "tree.prefab"));
            var app = Installed(yesterday);
            Repaint("bark", 2);
            var today = Build(BundleCompression.None, LocalGroup("forest", "tree.prefab"));
            Repaint("bark", 1);
            string downloads = Path.Combine(Root, "downloads_beside_an_open_bundle");
            var source = App(yesterday, app, cache: downloads);

            var second = App(yesterday, app, cache: downloads);
            await AssertRefusedUntil(await second.LoadAsync<GameObject>("tree"), () => second.Release("tree"));

            var service = ContentCatalogService.Initialize(
                "small", app.Catalog, new ContentServiceOptions { PlatformFolder = app.Folder, CacheDirectory = downloads });
            await AssertRefusedUntil(service.LoadAsset<GameObject>("tree"), () => service.Unload("tree"));

            var newer = App(today, app, cache: downloads); // other bytes, and the same name
            await AssertRefusedUntil(await newer.LoadAsync<GameObject>("tree"), () => newer.Release("tree"));

            async UniTask AssertRefusedUntil(GameObject open, Action close)
            {
                Assert.IsTrue(open);
                string refusal = null;
                try { await source.LoadAsync<GameObject>("tree"); }
                catch (ContentDeliveryException error) { refusal = error.Message; }
                close();
                StringAssert.Contains("lies inside of the app. The file has the right bytes", refusal);
                StringAssert.DoesNotContain("damaged", refusal);
                Assert.AreEqual("bark*1", PictureOf(await source.LoadAsync<GameObject>("tree")));
                source.Release("tree");
            }
        });

        // ----- an app in the store -----

        /// <summary>
        /// Two releases, each with an app and a publish, and every group is Local. The second one has another tree and a hut.
        /// </summary>
        /// <returns>The server, what the two apps have inside, and the files that the second publish has brought.</returns>
        private (string Origin, string Yesterday, string Today, string[] News) ReleaseTwice(string name)
        {
            string origin = Path.Combine(Root, name), server = Path.Combine(origin, AssetBundleLayout.AssetBundlesFolder, ContentPlatform.ActivePlatformFolder());
            var config = MakeConfig(name, isOffline: false);
            string Release(string app, params string[] groups)
            {
                var report = CatalogEditorBuildRunner.Build(config, groups.Select(group => LocalGroup(group, group + ".prefab")).ToArray());
                CopyFiles(report.PublishDirectory, server);
                CopyFiles(ContentPlatform.GetEmbeddedAssetBundlePath(), Path.Combine(origin, app));
                return Path.Combine(origin, app);
            }

            using (PutContentOfTheGameAside())
            {
                string yesterday = Release("yesterday", "tree", "boat");
                string[] before = NamesIn(server);
                Repaint("bark", 2);
                string today = Release("today", "tree", "boat", "hut");
                Repaint("bark", 1);
                return (origin, yesterday, today, NamesIn(server).Except(before).ToArray());
            }
        }

        private static void Repaint(string material, int scale)
        {
            Load<Material>(material + ".mat").mainTextureScale = new Vector2(scale, scale);
            AssetDatabase.SaveAssets();
        }

        private static RemoteContentConfig ServerAt(string origin, string catalog = null) =>
            new RemoteContentConfig(new Uri(origin).AbsoluteUri, ContentPlatform.ActivePlatformFolder(), catalog);

        [UnityTest]
        public IEnumerator AnAppInTheStore_DownloadsWhatIsNewInTheLocalGroups_UntilAnUpdateHasItInside() => UniTask.ToCoroutine(async () =>
        {
            var (origin, yesterday, today, news) = ReleaseTwice("store");
            string downloads = Path.Combine(Root, "downloads_in_the_store");
            var remote = ServerAt(origin);
            ContentServiceOptions Device(string app) => new ContentServiceOptions { PlatformFolder = app, CacheDirectory = downloads };

            // No update from the store yet. What has changed and what is new comes from the server, and the boat is in the app.
            var start = await ContentDeliveryBootstrap.InitializeWithFallbackAsync(remote, Device(yesterday));
            Assert.AreEqual(CatalogSource.Download, start.Origin, start.Error);
            await AssertEverythingIsThere(start.Source);
            Assert.AreEqual(3, news.Length, "the catalog, the bundle of the tree and the one of the hut");
            CollectionAssert.AreEquivalent(news, NamesIn(downloads));

            // The next start has it all. The synchronous service looks in the same places.
            var next = await ContentCatalogService.AcquireCatalogAsync(remote, Device(yesterday));
            Assert.AreEqual(CatalogSource.Cached, next.Source, next.Error);
            Assert.IsTrue((await ContentCatalogService.Current.DownloadCatalogContentAsync(remote)).Skipped, "nothing is missing");
            foreach (var (address, picture) in s_today)
            {
                Assert.AreEqual(picture, PictureOf(ContentCatalogService.Current.LoadAsset<GameObject>(address)));
                ContentCatalogService.Current.Unload(address);
            }

            // The update from the store has everything inside and needs neither the server nor the downloads.
            Directory.Delete(Path.Combine(origin, AssetBundleLayout.AssetBundlesFolder), true);
            Directory.Delete(downloads, true);
            start = await ContentDeliveryBootstrap.InitializeWithFallbackAsync(remote, Device(today));
            Assert.AreEqual(CatalogSource.Embedded, start.Origin, start.Error);
            await AssertEverythingIsThere(start.Source);
            Assert.IsFalse(Directory.Exists(downloads), "nothing is written");
        });

        [UnityTest]
        public IEnumerator AStartThatNamesACatalogOfTheServer_StillOpensWhatTheAppHasInside([Values] bool withEnvironments) => UniTask.ToCoroutine(async () =>
        {
            var (origin, yesterday, _, news) = ReleaseTwice("named" + withEnvironments);
            string catalog = news.Single(file => file.StartsWith("catalog")), downloads = Path.Combine(Root, "downloads_beside_a_named_catalog" + withEnvironments);
            var server = ServerAt(origin, catalog);
            var environments = new ContentEnvironments(
                new Dictionary<string, string> { ["dev"] = server.OriginUrl, ["prod"] = "https://nobody.asks.this" }, active: "dev");
            using (PutContentOfTheGameAside())
            {
                CopyFiles(yesterday, ContentPlatform.GetEmbeddedAssetBundlePath());
                await AssertEverythingIsThere(withEnvironments
                    ? await ContentDeliveryBootstrap.InitializeAsync(environments, server.GetCatalogUrl(), downloads)
                    : await ContentDeliveryBootstrap.InitializeAsync(server.ResolveContentUrl(), server.GetCatalogUrl(), downloads));
            }
            CollectionAssert.AreEquivalent(news.Where(file => file != catalog), NamesIn(downloads), "the boat is in the app");
        });

        private static readonly (string Address, string Picture)[] s_today = { ("tree", "bark*2"), ("boat", "sail*1"), ("hut", "roof*1") };

        private static async UniTask AssertEverythingIsThere(RemoteBundleAssetSource source)
        {
            Assert.IsTrue(SpriteAtlasBinder.IsEnabled, "Unity asks for an atlas when a picture needs it");
            foreach (var (address, picture) in s_today)
            {
                Assert.AreEqual(picture, PictureOf(await source.LoadAsync<GameObject>(address)));
                source.Release(address);
            }
        }

        [Test]
        public void TheSynchronousService_LooksInTheSamePlaces()
        {
            var report = Build(BundleCompression.None, LocalGroup("forest", "tree.prefab"), Group("seaside", "boat.prefab"));
            var app = Installed(report);
            string downloads = Path.Combine(Root, "downloads_of_the_service");
            var service = ContentCatalogService.Initialize(
                "small", app.Catalog, new ContentServiceOptions { PlatformFolder = app.Folder, CacheDirectory = downloads });
            Assert.AreEqual("bark*1", PictureOf(service.LoadAsset<GameObject>("tree")));
            service.Unload("tree");

            var seaside = report.Bundles.Single(b => b.Name == "seaside");
            Directory.CreateDirectory(downloads);
            File.Copy(Path.Combine(report.PublishDirectory, seaside.Hash), Path.Combine(downloads, seaside.Hash));
            Assert.AreEqual("sail*1", PictureOf(service.LoadAsset<GameObject>("boat")));
            service.Unload("boat");
        }
    }
}
