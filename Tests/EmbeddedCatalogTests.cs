using System;
using System.Collections;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// The catalog inside of the app. The reader finds it as a file, and as the URL it is inside of an Android package;
    /// whatever is broken is "not found" with the path and never an exception. The resolver opens the app with it when the
    /// server does not help. Which catalog is the right one is decided in the core and tested there.
    /// An app can also name a catalog of the server itself, and that one is checked in the same way.
    /// </summary>
    public sealed class EmbeddedCatalogTests
    {
        private const string Pointer = AssetBundleLayout.EmbeddedCatalogPointerFileName;
        private const string CatalogName = "catalog_test_v1.0_b1_dev_abcd.lzma";

        private string _folder;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Application.temporaryCachePath, "pf_cd_embedded_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            // The start of an app registers its source and the hook for atlases, and both would stay for the other tests.
            AssetManager.ResetForTests();
            SpriteAtlasBinder.Disable();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        private string FolderUrl => new Uri(_folder).AbsoluteUri;

        private void Put(string name, byte[] bytes) => File.WriteAllBytes(Path.Combine(_folder, name), bytes);

        private void Put(string name, string text) => Put(name, Encoding.UTF8.GetBytes(text));

        private static byte[] CatalogBytes() =>
            CatalogBinary.Write(new Catalog(Array.Empty<CatalogBundle>(), Array.Empty<CatalogAsset>(), "inside"));

        private void AssertMiss(string file, string when)
        {
            var read = EmbeddedCatalogReader.ReadAsync(_folder).GetAwaiter().GetResult();
            Assert.IsFalse(read.Found, when);
            Assert.IsNull(read.Catalog, when);
            StringAssert.Contains(Path.Combine(_folder, file), read.Problem, when);
        }

        [Test]
        public void Reader_TakesWhateverIsBrokenAsNotFound_AndNamesTheFile()
        {
            AssertMiss(Pointer, "nothing there");

            Put(Pointer, " \n");
            AssertMiss(Pointer, "an empty pointer");

            Put(Pointer, CatalogName);
            AssertMiss(CatalogName, "a pointer without its catalog");

            byte[] half = CatalogBytes();
            Array.Resize(ref half, half.Length / 2);
            foreach (byte[] damaged in new[] { new byte[0], Encoding.UTF8.GetBytes("404: Not Found"), half })
            {
                Put(CatalogName, damaged);
                AssertMiss(CatalogName, "a damaged catalog of " + damaged.Length + " bytes");
            }
        }

        [UnityTest]
        public IEnumerator Reader_FindsTheCatalog_AsFileAndAsUrl() => UniTask.ToCoroutine(async () =>
        {
            string json = CatalogJson.ToJson(Array.Empty<CatalogBundle>(), Array.Empty<CatalogAsset>(), contentHash: "inside");
            foreach (byte[] form in new[] { CatalogBytes(), Encoding.UTF8.GetBytes(json) })
            {
                Put(Pointer, CatalogName + "\n");
                Put(CatalogName, form);
                foreach (string folder in new[] { _folder, FolderUrl })
                {
                    var read = await EmbeddedCatalogReader.ReadAsync(folder);
                    Assert.IsTrue(read.Found, read.Problem);
                    Assert.AreEqual(CatalogName, read.FileName);
                    Assert.AreEqual("inside", read.Catalog.ContentHash);
                    Assert.IsNull(read.Problem);
                }
            }
        });

        [UnityTest]
        public IEnumerator Reader_TakesWhateverIsBrokenByUrlAsNotFound() => UniTask.ToCoroutine(async () =>
        {
            var missing = await EmbeddedCatalogReader.ReadAsync(FolderUrl);
            Assert.IsFalse(missing.Found);
            StringAssert.Contains(FolderUrl + "/" + Pointer, missing.Problem);

            Put(Pointer, "");
            var empty = await EmbeddedCatalogReader.ReadAsync(FolderUrl);
            Assert.IsFalse(empty.Found);
            StringAssert.Contains("names no catalog", empty.Problem, "the reason is the same as for a file on the disk");
        });

        [Test]
        public void Reader_LogsThePathOfAMiss()
        {
            string path = Path.Combine(ContentPlatform.GetEmbeddedAssetBundlePath("NoSuchPlatform"), Pointer);
            LogAssert.Expect(LogType.Warning, new Regex(Regex.Escape(path)));

            Assert.IsFalse(EmbeddedCatalogReader.TryReadEmbeddedCatalogAsync("NoSuchPlatform").GetAwaiter().GetResult().Found);
        }

        // ---- the resolver ----

        private sealed class DeadServer : IDownloadTransport
        {
            public int Calls;

            public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default)
            {
                Calls++;
                return Task.FromException<byte[]>(new NetworkException("no answer"));
            }

            public Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default) =>
                DownloadBytesAsync(url, cancellationToken);
        }

        private string Cache => Path.Combine(_folder, "cache");

        // As the platform folder an absolute path leads to the folder of the test, so the real StreamingAssets stay as they are.
        private UniTask<CatalogResolveResult> Resolve(
            string origin, IDownloadTransport server, TimeSpan? pointerTimeLimit = null, TimeSpan? catalogTimeLimit = null, string nameInConfig = null) =>
            RemoteCatalogResolver.ResolveAsync(
                new RemoteContentConfig(origin, "Android", nameInConfig),
                new ContentServiceOptions
                {
                    PlatformFolder = _folder, CacheDirectory = Cache, Transport = server,
                    PointerTimeLimit = pointerTimeLimit, CatalogTimeLimit = catalogTimeLimit,
                });

        [UnityTest]
        public IEnumerator Resolver_WithoutServerAddress_OpensTheOneInside() => UniTask.ToCoroutine(async () =>
        {
            Put(Pointer, CatalogName);
            Put(CatalogName, CatalogBytes());
            var server = new DeadServer();

            var result = await Resolve(string.Empty, server);
            Assert.IsTrue(result.Success, result.Error);
            Assert.AreEqual("inside", result.Catalog.ContentHash);
            Assert.AreEqual(CatalogSource.Embedded, result.Source);
            Assert.AreEqual(0, server.Calls, "nobody is asked");
        });

        [UnityTest]
        public IEnumerator Resolver_WithDeadServer_OpensTheOneInside_AndWarns() => UniTask.ToCoroutine(async () =>
        {
            Put(Pointer, CatalogName);
            Put(CatalogName, CatalogBytes());
            LogAssert.Expect(LogType.Warning, new Regex(Regex.Escape(CatalogName) + ".*no answer"));

            var result = await Resolve("https://nobody.invalid", new DeadServer());
            Assert.IsTrue(result.Success, result.Error);
            Assert.AreEqual("inside", result.Catalog.ContentHash);
            Assert.AreEqual(CatalogSource.Embedded, result.Source);
        });

        [UnityTest]
        public IEnumerator Resolver_WithDeadServer_AndNothingInside_FailsWithBothReasons() => UniTask.ToCoroutine(async () =>
        {
            var result = await Resolve("https://nobody.invalid", new DeadServer());
            Assert.IsFalse(result.Success);
            Assert.IsNull(result.Catalog);
            StringAssert.Contains("no answer", result.Error);
            StringAssert.Contains(Path.Combine(_folder, Pointer), result.Error);
        });

        private const string ServerFolder = "AssetBundles/Android/";

        /// <summary>Puts a catalog and its pointer on the server, as the build does. Returns the name of the catalog.</summary>
        private static string Publish(TestServer server, int build, bool isLocal = false)
        {
            var hasher = new XxHash3ContentHasher();
            var bundle = new CatalogBundle { Name = "forest", Hash = "0011", Local = isLocal };
            byte[] file = CatalogBinary.Write(new Catalog(
                new[] { bundle }, Array.Empty<CatalogAsset>(), Catalog.ComputeContentHash(new[] { bundle.Hash }, hasher)));
            string name = CatalogNameVersion.Compose("test", "1.0", build, "dev", hasher.Compute(file));
            server.Put(ServerFolder + name, file);
            server.Put(ServerFolder + AssetBundleLayout.RemoteCatalogPointerFileName, Encoding.UTF8.GetBytes(AssetBundleLayout.CatalogFileNameKey + "=" + name));
            return name;
        }

        [UnityTest]
        public IEnumerator Resolver_TakesTheNewestFromTheServer_WhenItsHashesAreRight() => UniTask.ToCoroutine(async () =>
        {
            Put(Pointer, CatalogName);
            Put(CatalogName, CatalogBytes());
            using var server = new TestServer();
            string newest = Publish(server, build: 2);

            var result = await Resolve(server.Url, null);
            Assert.AreEqual(CatalogSource.Download, result.Source, result.Error);
            Assert.IsTrue(result.Catalog.TryGetBundle("forest", out _));
            CollectionAssert.AreEqual(new[] { newest }, Array.ConvertAll(Directory.GetFiles(Cache), Path.GetFileName));
            Assert.AreEqual(CatalogSource.Cached, (await Resolve(server.Url, null)).Source);

            // The same catalog under another name: the name stands for other bytes.
            byte[] file = File.ReadAllBytes(Path.Combine(Cache, newest));
            string other = Publish(server, build: 3).Replace("_dev_", "_dev_0");
            server.Put(ServerFolder + other, file);
            server.Put(ServerFolder + AssetBundleLayout.RemoteCatalogPointerFileName, Encoding.UTF8.GetBytes(AssetBundleLayout.CatalogFileNameKey + "=" + other));
            LogAssert.Expect(LogType.Warning, new Regex(Regex.Escape(CatalogName) + ".*" + Regex.Escape(other) + ".*other bytes than its name says"));
            Assert.AreEqual(CatalogSource.Embedded, (await Resolve(server.Url, null)).Source);
            CollectionAssert.AreEqual(new[] { newest }, Array.ConvertAll(Directory.GetFiles(Cache), Path.GetFileName), "it is not kept");
        });

        [UnityTest]
        public IEnumerator Resolver_KnowsFromTheCatalogInside_WhatTheAppHas() => UniTask.ToCoroutine(async () =>
        {
            var start = new CatalogBundle { Name = "start", Hash = "00aa", Local = true };
            Put(Pointer, CatalogName);
            Put(CatalogName, CatalogBinary.Write(new Catalog(new[] { start }, Array.Empty<CatalogAsset>())));
            using var server = new TestServer();
            Publish(server, build: 2, isLocal: true);

            var result = await Resolve(server.Url, null);
            Assert.AreEqual(CatalogSource.Download, result.Source, result.Error);
            Assert.AreEqual(BundlePlace.InTheApp, result.Places.Find(start, out string path), "its catalog is not the one in use, but the file is there");
            Assert.AreEqual(Path.Combine(_folder, "00aa.bundle"), path);

            result.Catalog.TryGetBundle("forest", out var forest);
            Assert.AreEqual(BundlePlace.Missing, result.Places.Find(forest, out path), "only the next app has it inside");
            Assert.AreEqual(Path.Combine(Cache, "0011"), path);
        });

        // The Wi-Fi of a hotel answers every question with a page of its own. Unity's JSON reads it like a catalog in which
        // everything is missing.
        [UnityTest]
        public IEnumerator Resolver_WithAPageInsteadOfTheCatalog_OpensTheOneInside() => UniTask.ToCoroutine(async () =>
        {
            const string named = "catalog_test_v1.0_b2_dev.lzma"; // by the config, which does not know the hash
            Put(Pointer, CatalogName);
            Put(CatalogName, CatalogBytes());
            using var server = new TestServer();
            foreach (string page in new[] { "{}", "{\"error\":\"please log in\"}" })
            {
                foreach (string file in new[] { AssetBundleLayout.RemoteCatalogPointerFileName, named })
                    server.Put(ServerFolder + file, Encoding.UTF8.GetBytes(page));
                LogAssert.Expect(LogType.Warning, new Regex(Regex.Escape(CatalogName) + ".*" + Regex.Escape(named) + ".*names no bundle"));

                var result = await Resolve(server.Url, null, nameInConfig: named);
                Assert.AreEqual(CatalogSource.Embedded, result.Source, page);
                Assert.IsFalse(Directory.Exists(Cache), "nothing is kept");
            }
        });

        [UnityTest]
        public IEnumerator AStartThatNamesItsCatalog_OpensOnlyOneThatWasBuilt() => UniTask.ToCoroutine(async () =>
        {
            using var server = new TestServer();
            string folder = server.Url + ServerFolder, built = Publish(server, build: 2);
            UniTask<RemoteBundleAssetSource> Start(string catalog) => ContentDeliveryBootstrap.InitializeAsync(folder, folder + catalog, Cache);
            async UniTask AssertRefused(string catalog, string why)
            {
                try { await Start(catalog); }
                catch (ContentDeliveryException error)
                {
                    StringAssert.Contains(why, error.Message);
                    return;
                }
                Assert.Fail(catalog + " was opened");
            }

            var source = await Start(built + "?token=1"); // what stands behind the file is no part of its name
            CollectionAssert.Contains(AssetManager.Sources, source, "the app loads from it");
            Assert.IsTrue(SpriteAtlasBinder.IsEnabled, "and Unity gets the atlases out of it");

            server.Put(ServerFolder + built, CatalogBytes());
            await AssertRefused(built, "other bytes than its name says");
            server.Put(ServerFolder + "catalog.json", Encoding.UTF8.GetBytes("{\"error\":\"please log in\"}")); // the Wi-Fi of a hotel
            await AssertRefused("catalog.json", "names no bundle");
        });

        [UnityTest]
        public IEnumerator Resolver_WithASilentServer_OpensTheOneInside_WhenTheTimeIsOver([Values] bool isPointer) => UniTask.ToCoroutine(async () =>
        {
            Put(Pointer, CatalogName);
            Put(CatalogName, CatalogBytes());
            using var server = new TestServer();
            string silent = Publish(server, build: 2);
            if (isPointer) silent = AssetBundleLayout.RemoteCatalogPointerFileName;
            server.Put(ServerFolder + silent, new byte[10], silentAfter: 0);
            LogAssert.Expect(LogType.Warning, new Regex(Regex.Escape(silent) + ".*did not come within 0"));
            TimeSpan soon = TimeSpan.FromMilliseconds(200), late = TimeSpan.FromHours(1);
            var clock = System.Diagnostics.Stopwatch.StartNew();

            var result = await Resolve(server.Url, null, isPointer ? soon : late, isPointer ? late : soon);
            Assert.AreEqual(CatalogSource.Embedded, result.Source, result.Error);
            Assert.Less(clock.Elapsed, TimeSpan.FromSeconds(5), "the app says how long it waits");
        });
    }
}
