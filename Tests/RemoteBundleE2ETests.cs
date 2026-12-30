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
using PFound.ContentDelivery.Transport;
using static PFound.ContentDelivery.Tests.TestTools;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// Full remote path proven against a real AssetBundle built in setup: catalog resolve → provision over
    /// file:// → hash-verify → cache → AssetBundle load → resolve asset by address. The CDN is stood in by a
    /// local origin directory (content-addressed file names), exactly as <c>DirectoryUploader</c> would publish.
    /// </summary>
    public sealed class RemoteBundleE2ETests
    {
        private const string AssetFolder = "Assets/__pf_cd_e2e";
        private const string Address = "mat/red";
        private const string PrefabAddress = "prefab/tent";
        private const string BallAddress = "prefab/ball"; // in a bundle of its own, its material lies in the other one
        private const string NamelessAddress = "nameless"; // a mistake in the catalog: Unity throws at an empty name

        private string _root;
        private string _origin;
        private string _cache;
        private Catalog _catalog;
        private string _hash;
        private string _ballHash;

        [OneTimeSetUp]
        public void BuildBundle()
        {
            _root = NewPlace("e2e");
            _origin = Path.Combine(_root, "origin");
            _cache = Path.Combine(_root, "cache");
            string staging = Path.Combine(_root, "staging");
            Directory.CreateDirectory(_origin);
            Directory.CreateDirectory(staging);

            if (!AssetDatabase.IsValidFolder(AssetFolder)) AssetDatabase.CreateFolder("Assets", "__pf_cd_e2e");
            var material = new Material(Shader.Find("Unlit/Color")) { name = "Red" };
            string matPath = AssetFolder + "/Red.mat";
            AssetDatabase.CreateAsset(material, matPath);
            var tent = new GameObject("Tent");
            string prefabPath = AssetFolder + "/Tent.prefab";
            PrefabUtility.SaveAsPrefabAsset(tent, prefabPath);
            UnityEngine.Object.DestroyImmediate(tent);
            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ball.GetComponent<Renderer>().sharedMaterial = material;
            string ballPath = AssetFolder + "/Ball.prefab";
            PrefabUtility.SaveAsPrefabAsset(ball, ballPath);
            UnityEngine.Object.DestroyImmediate(ball);
            AssetDatabase.SaveAssets();

            var builds = new[]
            {
                new AssetBundleBuild
                {
                    assetBundleName = "e2e_bundle",
                    assetNames = new[] { matPath, prefabPath },
                    addressableNames = new[] { Address, PrefabAddress },
                },
                new AssetBundleBuild { assetBundleName = "e2e_ball", assetNames = new[] { ballPath }, addressableNames = new[] { BallAddress } },
            };
            var manifest = BuildPipeline.BuildAssetBundles(
                staging, builds, BuildAssetBundleOptions.ChunkBasedCompression, EditorUserBuildSettings.activeBuildTarget);
            Assert.IsNotNull(manifest, "bundle build failed");
            CollectionAssert.AreEqual(new[] { "e2e_bundle" }, manifest.GetAllDependencies("e2e_ball"));

            _hash = Publish(staging, "e2e_bundle");
            _ballHash = Publish(staging, "e2e_ball");
            _catalog = CatalogOf(Bundle("e2e_bundle", _hash), Bundle("e2e_ball", _ballHash, "e2e_bundle"));
        }

        [SetUp]
        public void Begin() => AssetManager.ResetForTests();

        [TearDown]
        public void End() => AssetManager.ResetForTests();

        private string Publish(string staging, string bundle)
        {
            string hash = ContentHash.ComputeFile(Path.Combine(staging, bundle));
            File.Copy(Path.Combine(staging, bundle), Path.Combine(_origin, hash), true);
            return hash;
        }

        private static CatalogBundle Bundle(string name, string hash, params string[] dependencies) =>
            new CatalogBundle { Name = name, Hash = hash, Dependencies = dependencies };

        private static Catalog CatalogOf(params CatalogBundle[] bundles) => new Catalog(
            bundles,
            new[]
            {
                new CatalogAsset { Address = Address, Bundle = "e2e_bundle", AssetName = Address, Phase = 0 },
                new CatalogAsset { Address = PrefabAddress, Bundle = "e2e_bundle", AssetName = PrefabAddress, Phase = 0 },
                new CatalogAsset { Address = BallAddress, Bundle = "e2e_ball", AssetName = BallAddress, Phase = 0 },
                new CatalogAsset { Address = NamelessAddress, Bundle = "e2e_bundle", AssetName = string.Empty, Phase = 0 },
            });

        // Bundle hash computed with the SHA-256 ContentHash helper above → pin the source to SHA-256.
        private RemoteBundleAssetSource OpenSource() => OpenSource(_catalog, new UnityWebRequestTransport(), _cache);

        private RemoteBundleAssetSource OpenSource(Catalog catalog, IDownloadTransport transport, string cache) => new RemoteBundleAssetSource(
            catalog, transport, new BundlePlaces(cache), new Uri(_origin).AbsoluteUri, hasher: new Sha256ContentHasher());

        private string FreshCache() => Path.Combine(_root, "cache_" + Guid.NewGuid().ToString("N"));

        // Unity refuses a file that it has open already, with an error in the log. So this also finds what was forgotten.
        private static void AssertClosed(RemoteBundleAssetSource source, string cache, params string[] hashes)
        {
            CollectionAssert.IsEmpty(source.SnapshotBundleRows(), "nothing is open");
            foreach (string hash in hashes) AssertUnityOpens(Path.Combine(cache, hash), "also not for Unity");
        }

        [OneTimeTearDown]
        public void Cleanup()
        {
            bool isGone = AssetDatabase.DeleteAsset(AssetFolder);
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
            Assert.IsTrue(isGone, AssetFolder);
        }

        [UnityTest]
        public IEnumerator LoadsRealBundleByAddress_AndMissesUnknown() => UniTask.ToCoroutine(async () =>
        {
            var source = OpenSource();

            var loaded = await source.LoadAsync<Material>(Address);
            Assert.IsNotNull(loaded, "asset should load from the provisioned bundle");
            Assert.AreEqual("Red", loaded.name);

            var unknown = await source.LoadAsync<Material>("does/not/exist");
            Assert.IsNull(unknown, "address absent from the catalog must miss so a fallback source can try");

            source.Release(Address); // unload the bundle so a re-run can load the file again
        });

        [UnityTest]
        public IEnumerator AskingForAComponent_IsAnAssertion_BecauseABundleFindsNone() => UniTask.ToCoroutine(async () =>
        {
            var source = OpenSource();
            var said = new Regex(Regex.Escape(PrefabAddress) + ".*Transform");

            LogAssert.Expect(LogType.Assert, said);
            Assert.IsNull(await source.LoadAsync<Transform>(PrefabAddress), "every GameObject has one, and the bundle does not find it");
            Assert.IsNotNull(await source.LoadAsync<GameObject>(PrefabAddress), "the prefab is there");
            source.Release(PrefabAddress);

            // The sync service reads the same bundle, from the cache that the source has filled.
            var service = ContentCatalogService.Initialize("e2e", _catalog, new ContentServiceOptions { CacheDirectory = _cache });
            LogAssert.Expect(LogType.Assert, said);
            LogAssert.Expect(LogType.Error, said);
            Assert.IsNull(service.LoadAsset<Transform>(PrefabAddress));
        });

        [UnityTest]
        public IEnumerator AHundredAtOnce_DownloadAndOpenABundleOnce() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            var transport = new RecordingTransport(new UnityWebRequestTransport());
            var source = OpenSource(_catalog, transport, cache);
            var addresses = Enumerable.Range(0, 100).Select(i => i % 2 == 0 ? PrefabAddress : BallAddress).ToArray();

            var preload = source.PreloadAsync(AssetPhase.Deferred); // it wants both bundles too
            var loaded = await UniTask.WhenAll(addresses.Select(address => source.LoadAsync<GameObject>(address)));
            await preload;

            CollectionAssert.AllItemsAreNotNull(loaded);
            Assert.AreEqual(2, transport.Fetches.Count, "two bundles, each downloaded once");
            Assert.AreEqual(100, source.SnapshotBundleRows().Single(row => row.Name == "e2e_bundle").RefCount, "the balls need it too");
            Assert.AreEqual(50, source.SnapshotBundleRows().Single(row => row.Name == "e2e_ball").RefCount);

            foreach (string address in addresses.Skip(1)) source.Release(address);
            Assert.AreEqual("e2e_bundle", source.SnapshotBundleRows().Single().Name, "one tent is left");
            source.Release(BallAddress); // one too many
            Assert.AreEqual(1, source.SnapshotBundleRows().Single().RefCount);
            source.Release(PrefabAddress);
            AssertClosed(source, cache, _hash, _ballHash);
        });

        [UnityTest]
        public IEnumerator AsTheGameDoesIt_ManyRequests_AndSomeLeaveBeforeTheirAssetIsThere() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            var transport = new RecordingTransport(new UnityWebRequestTransport());
            var source = OpenSource(_catalog, transport, cache);
            AssetManager.RegisterSource(source);
            var stays = new AssetLoader("place");
            var leaves = new AssetLoader("place");

            var handles = Enumerable.Range(0, 120).Select(i => (i % 3 == 0 ? leaves : stays)
                .LoadAssetAsync<GameObject>(i % 2 == 0 ? PrefabAddress : BallAddress)).ToArray();
            var material = leaves.LoadAssetAsync<Material>(Address); // nobody else wants it
            leaves.Dispose();
            await UniTask.WhenAll(handles.Select(handle => handle.Task).Append(material.Task));

            Assert.AreEqual(80, handles.Count(handle => handle.Result != null), "those who stayed");
            Assert.IsNull(material.Result);
            Assert.AreEqual(2, transport.Fetches.Count, "each bundle once");
            Assert.AreEqual(80, AssetManager.RefCount(PrefabAddress) + AssetManager.RefCount(BallAddress));
            Assert.AreEqual(2, source.SnapshotBundleRows().Single(row => row.Name == "e2e_bundle").RefCount, "the tent and the ball, not the material");

            stays.Dispose();
            AssertClosed(source, cache, _hash, _ballHash);
        });

        [UnityTest]
        public IEnumerator BundlesThatSomebodyElseHasUnloaded_AreGivenBackToo() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            var source = OpenSource(_catalog, new UnityWebRequestTransport(), cache);
            AssetManager.RegisterSource(source);
            var loader = new AssetLoader("place");
            await loader.LoadAssetAsync<GameObject>(PrefabAddress);
            await loader.LoadAssetAsync<GameObject>(BallAddress);

            // What AssetBundle.UnloadAllAssetBundles(false) does to them, wherever it is called.
            var ours = AssetBundle.GetAllLoadedAssetBundles().Where(bundle => bundle.name.StartsWith("e2e_")).ToArray();
            Assert.AreEqual(2, ours.Length);
            foreach (var bundle in ours) bundle.Unload(false);

            loader.Dispose();
            AssertClosed(source, cache, _hash, _ballHash);
            Assert.IsNotNull(await loader.LoadAssetAsync<GameObject>(BallAddress), "the next request opens them again");
            loader.Dispose();
            AssertClosed(source, cache, _hash, _ballHash);
        });

        [UnityTest]
        public IEnumerator AFailingBundle_LeavesNothingOpen([Values] bool isDependency) => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            // The first dependency is there and opens. Then the second one fails, or the bundle itself.
            var catalog = isDependency
                ? CatalogOf(Bundle("e2e_bundle", _hash), Bundle("e2e_second", "not_there"), Bundle("e2e_ball", _ballHash, "e2e_bundle", "e2e_second"))
                : CatalogOf(Bundle("e2e_bundle", _hash), Bundle("e2e_ball", "not_there", "e2e_bundle"));
            var source = OpenSource(catalog, new UnityWebRequestTransport(), cache);

            LogAssert.Expect(LogType.Error, new Regex($"The bundle '{(isDependency ? "e2e_second" : "e2e_ball")}' did not come")); // once for both
            var first = source.LoadAsync<GameObject>(BallAddress);
            var second = source.LoadAsync<GameObject>(BallAddress);
            StringAssert.Contains("not_there", (await ErrorOf(first)).Message, "it says what is missing");
            StringAssert.Contains("not_there", (await ErrorOf(second)).Message, "to everybody");
            AssertClosed(source, cache, _hash);
        });

        [UnityTest]
        public IEnumerator ABundleThatCameInBetween_IsANewTroubleWhenItIsMissingAgain() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache(), server = Path.Combine(_root, "server_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(server);
            AssetManager.RegisterSource(new RemoteBundleAssetSource(
                _catalog, new UnityWebRequestTransport(), new BundlePlaces(cache), new Uri(server).AbsoluteUri, hasher: new Sha256ContentHasher()));
            using var log = new HeardInTheLog();
            await AssetManager.LoadAssetAsync<GameObject>(PrefabAddress).Task;
            await AssetManager.LoadAssetAsync<GameObject>(PrefabAddress).Task; // soon after the first time, so nothing is said of it

            File.Copy(Path.Combine(_origin, _hash), Path.Combine(server, _hash));
            var tent = AssetManager.LoadAssetAsync<GameObject>(PrefabAddress);
            Assert.IsNotNull(await tent);
            tent.Release();
            foreach (string folder in new[] { server, cache }) File.Delete(Path.Combine(folder, _hash));

            log.Texts.Clear();
            await AssetManager.LoadAssetAsync<GameObject>(PrefabAddress).Task;
            Assert.AreEqual(2, log.Texts.Count, "the bundle and the address, without a pause");
            foreach (string text in log.Texts) StringAssert.DoesNotContain("since this was last said", text, "nothing of the times before");
        });

        [UnityTest]
        public IEnumerator NothingFoundInABundle_LeavesItClosed() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            var source = OpenSource(_catalog, new UnityWebRequestTransport(), cache);

            Assert.IsNull(await source.LoadAsync<Texture2D>(PrefabAddress), "a prefab is no picture");
            AssertClosed(source, cache, _hash);
            Assert.IsInstanceOf<ArgumentException>(await ErrorOf(source.LoadAsync<GameObject>(NamelessAddress)));
            AssertClosed(source, cache, _hash);

            // The blocking loader finds the same, and nobody but the log can say it.
            var service = ContentCatalogService.Initialize("e2e", _catalog, new ContentServiceOptions { CacheDirectory = cache });
            LogAssert.Expect(LogType.Error, new Regex("Load failed for 'prefab/tent' as Texture2D: The bundle 'e2e_bundle' came, .*of another type"));
            Assert.IsNull(service.LoadAsset<Texture2D>(PrefabAddress));
            AssertClosed(source, cache, _hash);
        });

        [UnityTest]
        public IEnumerator AnotherCatalogForTheBlockingLoader_ClosesTheBundlesOfTheOneBefore() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            var source = OpenSource(_catalog, new UnityWebRequestTransport(), cache);
            await source.PreloadAsync(AssetPhase.Deferred);
            var options = new ContentServiceOptions { CacheDirectory = cache };
            Assert.IsNotNull(ContentCatalogService.Initialize("first", _catalog, options).LoadAsset<GameObject>(BallAddress));

            var second = ContentCatalogService.Initialize("second", _catalog, options);
            Assert.AreSame(second, ContentCatalogService.Current);
            AssertClosed(source, cache, _hash, _ballHash);
        });

        // The bundle comes and opens, but the catalog says something else than what is in it, or somebody asks for the wrong type.
        [UnityTest]
        public IEnumerator WhatItsBundleDoesNotHave_IsToldWithBundleAssetAndType() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            var catalog = new Catalog(_catalog.AllBundles, new[]
            {
                new CatalogAsset { Address = "house", Bundle = "e2e_ball", AssetName = "house" },
                new CatalogAsset { Address = "tent", Bundle = "e2e_bundle", AssetName = PrefabAddress },
                new CatalogAsset { Address = "door", Bundle = "e2e_bundle", AssetName = PrefabAddress + "[door]" },
            });
            var source = OpenSource(catalog, new UnityWebRequestTransport(), cache);
            AssetManager.RegisterSource(source);
            var told = new HeardFailures();
            using var log = new HeardInTheLog();

            Assert.IsNull(await AssetManager.LoadAssetAsync<GameObject>("house"));
            var wrong = AssetManager.LoadAssetAsync<Material>("tent");
            var right = AssetManager.LoadAssetAsync<GameObject>("tent"); // waits for the same load
            Assert.IsNull(await wrong);
            Assert.IsNotNull(await right, "that it is no Material is no trouble of this one");
            Assert.IsNull(await AssetManager.LoadAssetAsync<Mesh>("door"));

            var reasons = new[]
            {
                "house: The bundle 'e2e_ball' came, but has no 'house' as GameObject: there is no 'house' in it.",
                "tent: The bundle 'e2e_bundle' came, but has no 'prefab/tent' as Material: it is there, but of another type.",
                "door: The bundle 'e2e_bundle' came, but has no 'prefab/tent[door]' as Mesh: 'prefab/tent' is there, but not this part of it.",
            };
            CollectionAssert.AreEqual(reasons, told);
            for (int i = 0; i < reasons.Length; i++) StringAssert.EndsWith(reasons[i].Substring(reasons[i].IndexOf(' ')), log.Texts[i], "one line in the log");
            Assert.AreEqual(3, log.Texts.Count);

            Assert.IsNull(await AssetManager.LoadAssetAsync<GameObject>("house"), "it is looked for again");
            Assert.AreEqual((4, 3), (told.Count, log.Texts.Count), "and told again, but not so soon in the log");
            right.Release();
            AssertClosed(source, cache, _hash, _ballHash);
        });

        [UnityTest]
        public IEnumerator ADamagedDownload_IsAnErrorWithNameAndFile_AndIsFetchedAgain() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            string file = Path.Combine(cache, _hash);
            Directory.CreateDirectory(cache);
            File.WriteAllText(file, "this is no bundle");
            var transport = new RecordingTransport(new UnityWebRequestTransport());
            var source = OpenSource(_catalog, transport, cache);

            LogAssert.Expect(LogType.Error, new Regex("Failed to read data for the AssetBundle '" + _hash)); // Unity itself, once
            LogAssert.Expect(LogType.Error, new Regex("The bundle 'e2e_bundle' did not come"));
            var first = source.LoadAsync<GameObject>(PrefabAddress);
            var second = source.LoadAsync<Material>(Address);
            var errors = new[] { await ErrorOf(first), await ErrorOf(second) };
            foreach (var error in errors)
            {
                Assert.IsInstanceOf<ContentDeliveryException>(error);
                Assert.IsTrue(((ContentDeliveryException)error).Retryable);
                StringAssert.Contains("'e2e_bundle'", error.Message);
                StringAssert.Contains(file, error.Message);
                StringAssert.Contains("has wrong bytes and is deleted", error.Message);
            }
            CollectionAssert.IsEmpty(source.SnapshotBundleRows(), "no null is kept as an open bundle");
            Assert.IsFalse(File.Exists(file), "the damaged file is gone");
            Assert.AreEqual(0, transport.Fetches.Count);

            Assert.IsNotNull(await source.LoadAsync<GameObject>(PrefabAddress), "the next request fetches it");
            Assert.AreEqual(1, transport.Fetches.Count);
            source.Release(PrefabAddress);
            AssertClosed(source, cache, _hash);
        });

        [UnityTest]
        public IEnumerator AWholeFileThatUnityRefuses_StaysAndTheErrorSaysSo() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            string published = Path.Combine(_root, "no_bundle");
            File.WriteAllText(published, "this is no bundle, and it was published like that");
            string hash = ContentHash.ComputeFile(published);
            File.Copy(published, Path.Combine(_origin, hash));
            var source = OpenSource(CatalogOf(Bundle("e2e_bundle", hash)), new UnityWebRequestTransport(), cache);

            LogAssert.Expect(LogType.Error, new Regex("Failed to read data for the AssetBundle '" + hash));
            LogAssert.Expect(LogType.Error, new Regex("The bundle 'e2e_bundle' did not come"));
            var error = (ContentDeliveryException)await ErrorOf(source.LoadAsync<GameObject>(PrefabAddress));

            StringAssert.Contains("has the right bytes and stays", error.Message);
            Assert.IsFalse(error.Retryable, "a second download would bring the same");
            Assert.IsTrue(File.Exists(Path.Combine(cache, hash)));
            CollectionAssert.IsEmpty(source.SnapshotBundleRows());
        });

        // Unity says no to a file that is right, because the same bundle is open already. A game asks again and again.
        [UnityTest]
        public IEnumerator WhatUnityRefuses_IsTriedAgainAfterAPause_OrWhenABundleWasClosed() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            var source = OpenSource(_catalog, new UnityWebRequestTransport(), cache);
            await source.PreloadAsync(AssetPhase.Deferred);
            var other = AssetBundle.LoadFromFile(Path.Combine(cache, _hash));

            using var log = new HeardInTheLog();
            var refusal = await ErrorOf(source.LoadAsync<Material>(Address));
            StringAssert.Contains("has the right bytes and stays", refusal.Message);
            for (int i = 0; i < 20; i++)
            {
                var again = await ErrorOf(source.LoadAsync<GameObject>(PrefabAddress));
                Assert.AreEqual(refusal.Message, again.Message);
                Assert.AreEqual("e2e_bundle", again.Data[LoadedBundleRegistry.MissingBundle], "so that each address has only a short line in the log");
            }
            Assert.AreEqual(2, log.Texts.Count, "Unity has written one error, and we have written one");

            await UniTask.WaitForSeconds(1.1f, ignoreTimeScale: true);
            Assert.AreEqual(refusal.Message, (await ErrorOf(source.LoadAsync<Material>(Address))).Message);
            Assert.AreEqual(4, log.Texts.Count, "it was tried again and told again");
            StringAssert.EndsWith("(+20 since this was last said)", log.Texts[3].Split('\n')[0]);

            other.Unload(true);
            Assert.IsNotNull(await source.LoadAsync<Material>(Address), "the next pause has just begun, but nothing is in the way any more");
            source.Release(Address);
            AssertClosed(source, cache, _hash);
        });
    }
}
