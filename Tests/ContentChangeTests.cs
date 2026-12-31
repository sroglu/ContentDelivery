using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Editor;
using PFound.ContentDelivery.Transport;
using static PFound.ContentDelivery.Tests.TestTools;
using Object = UnityEngine.Object;

namespace PFound.ContentDelivery.Tests
{
    /// <summary>
    /// The content is changed while the app runs. Two builds with the same bundles and addresses: in the first one every
    /// picture is red, in the second one blue. So the bundle with the pictures has other bytes, and the one with the prefabs
    /// has the same ones.
    /// </summary>
    public sealed class ContentChangeTests : SmallContent
    {
        private static readonly string[] Pictures = { "hero", "sun", "moon", "star", "cloud" };

        private sealed class Content
        {
            public Catalog Catalog;
            public string Server; // the folder with its files

            public string FileOf(string bundle) => FileOnServer(Server, Catalog, bundle);
            public string DownloadOf(string bundle) => AssetBundleLayout.NameOfDownload(Catalog.AllBundles.Single(b => b.Name == bundle));
        }

        private Content _red, _blue;

        [OneTimeSetUp]
        public void BuildBoth()
        {
            _red = Make(Color.red);
            _blue = Make(Color.blue);
            Assert.AreNotEqual(Path.GetFileName(_red.FileOf("core")), Path.GetFileName(_blue.FileOf("core")), "other pictures");
            Assert.AreEqual(Path.GetFileName(_red.FileOf("yard")), Path.GetFileName(_blue.FileOf("yard")), "the same prefabs");
        }

        [SetUp]
        public void Begin() => AssetManager.ResetForTests();

        [TearDown]
        public void End()
        {
            AssetManager.ResetForTests();
            AssetManager.DeferredUnloadFrames = 0;
            foreach (var bundle in AssetBundle.GetAllLoadedAssetBundles().Where(IsOurs).ToArray()) bundle.Unload(true); // for the next test
        }

        private Content Make(Color color)
        {
            foreach (string name in Pictures) Paint(name, color);
            MakePrefab("hut", hut => hut.AddComponent<SpriteRenderer>().sprite = Load<Sprite>("hero.png"));
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            new GameObject("tree").AddComponent<SpriteRenderer>().sprite = Load<Sprite>("hero.png");
            EditorSceneManager.SaveScene(scene, Folder + "/meadow.unity");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);

            var report = Build(BundleCompression.None, Group("core", Pictures.Select(p => p + ".png").ToArray()), Group("yard", "hut.prefab"),
                Group("places", "meadow.unity"));
            string server = Path.Combine(Root, "server_" + ColorUtility.ToHtmlStringRGB(color));
            FileUtil.CopyFileOrDirectory(report.PublishDirectory, server); // the next build writes its own files there
            return new Content { Catalog = CatalogJson.Parse(report.CatalogJson), Server = server };
        }

        private static void Paint(string name, Color color)
        {
            MakePicture(name, 16, () => color);
            TurnIntoSprite(name, hasReadablePixels: true);
        }

        /// <summary>A server that keeps everybody waiting until the test lets it answer.</summary>
        private sealed class SlowServer : IDownloadTransport
        {
            private readonly UnityWebRequestTransport _inner = new UnityWebRequestTransport();
            private readonly TaskCompletionSource<bool> _answers = new TaskCompletionSource<bool>();
            public int Asked;
            public bool IsBroken; // fails at once, and with the third and last attempt when the test lets it answer

            public void Answer() => _answers.TrySetResult(true);

            public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken) => throw new NotSupportedException("no bundle here is packed");

            public async Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken)
            {
                Asked++;
                if (!IsBroken || Asked == 3) await Task.WhenAny(_answers.Task, Task.Delay(Timeout.Infinite, IsBroken ? default : cancellationToken));
                if (IsBroken) throw new IOException("the server is broken");
                await _inner.DownloadToFileAsync(url, destinationPath, cancellationToken);
            }
        }

        private RemoteBundleAssetSource Open(Content content, string cache = null, IDownloadTransport transport = null) => new RemoteBundleAssetSource(
            content.Catalog, transport ?? new UnityWebRequestTransport(), new BundlePlaces(cache ?? FreshCache()), new Uri(content.Server).AbsoluteUri);

        private static readonly string[] s_bundles = { "core", "yard", "places" };
        private static bool IsOurs(AssetBundle bundle) => s_bundles.Contains(bundle.name);

        private static string[] OpenInUnity() => AssetBundle.GetAllLoadedAssetBundles().Where(IsOurs).Select(b => b.name).OrderBy(n => n).ToArray();

        // What the closing is for: the bundles of the other content can be opened now. Unity says no as long as one of the same
        // name is open or on its way.
        private void AssertTheBlueOnesOpen()
        {
            CollectionAssert.IsEmpty(OpenInUnity());
            foreach (string name in s_bundles) AssertUnityOpens(_blue.FileOf(name), name);
        }

        private static Color ColorOf(Sprite sprite) => sprite.texture.GetPixel(8, 8);

        // The reason why the bundles of a content have to be closed before the next one opens its own.
        [Test]
        public void UnityOpensNoSecondBundleOfTheSameName_NotEvenOneWithOtherBytes()
        {
            var first = AssetBundle.LoadFromFile(_red.FileOf("core"));
            LogAssert.Expect(LogType.Error, new Regex("another AssetBundle with the same files is already loaded"));
            Assert.IsNull(AssetBundle.LoadFromFile(_blue.FileOf("core")));

            first.Unload(false);
            var second = AssetBundle.LoadFromFile(_blue.FileOf("core"));
            Assert.IsNotNull(second, "it opens as soon as the other one is closed");
            second.Unload(true);
        }

        // After a refusal the file is looked at, which can take a while. Here a download of the same file holds it up.
        [UnityTest]
        public IEnumerator ARefusedBundle_IsTriedAtOnce_WhenTheOneInItsWayWasClosedMeanwhile() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            var source = Open(_blue, cache);
            await source.PreloadAsync(AssetPhase.Deferred);
            var inItsWay = AssetBundle.LoadFromFile(_red.FileOf("core"));
            using var log = new HeardInTheLog();
            var refused = ErrorOf(source.LoadAsync<Sprite>("hero"));
            File.Delete(Path.Combine(cache, _blue.DownloadOf("core")));
            var server = new SlowServer();
            var download = Open(_blue, cache, server).PreloadAsync(AssetPhase.Deferred);
            await UniTask.WaitUntil(() => log.Texts.Count > 0);
            await UniTask.DelayFrame(5); // Unity has said no, and now the look waits for the download

            inItsWay.Unload(true);
            server.Answer();
            await download;
            StringAssert.Contains("has the right bytes and stays", (await refused).Message);
            Assert.AreEqual(Color.blue, ColorOf(await source.LoadAsync<Sprite>("hero")), "nothing is in its way any more");
        });

        // ----- closing a source -----

        [UnityTest]
        public IEnumerator AClosedSource_HasGivenBackItsBundles_AndSaysSoToWhoeverComes() => UniTask.ToCoroutine(async () =>
        {
            var source = Open(_red);
            var hero = await source.LoadAsync<Sprite>("hero");
            await source.LoadAsync<Sprite>("hero");
            await source.LoadAsync<GameObject>("hut");
            CollectionAssert.AreEqual(new[] { "core", "yard" }, OpenInUnity());

            await source.CloseAsync();
            AssertTheBlueOnesOpen(); // so what was loaded twice is closed too, and what others need
            CollectionAssert.IsEmpty(source.SnapshotBundleRows());
            Assert.AreEqual(Color.red, ColorOf(hero), "the picture lives on");
            source.Release("hero"); // whoever has it does not have to know

            var closed = new List<Exception>
            {
                await ErrorOf(source.LoadAsync<Sprite>("sun")), await ErrorOf(source.AcquireSceneBundleAsync("meadow")),
                await ErrorOf(source.PreloadAsync(AssetPhase.Deferred)), await ErrorOf(source.PreloadPhasesSequentialAsync(AssetPhase.Deferred)),
            };
            foreach (var error in closed)
            {
                Assert.IsInstanceOf<ObjectDisposedException>(error);
                StringAssert.Contains("It is closed. Nothing can be loaded from it any more.", error.Message);
            }
            Assert.IsNull(await source.LoadAsync<Sprite>("somebody else's"), "what it does not know the next source may have");

            await source.CloseAsync(); // a second time changes nothing
        });

        [UnityTest]
        public IEnumerator Closing_WaitsForTheBundleThatIsJustBeingOpened() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            await Open(_red, cache).PreloadAsync(AssetPhase.Deferred);
            // The scene needs this one after the first, and nobody may open it any more: Unity would tell the log that it cannot.
            File.WriteAllText(Path.Combine(cache, _red.DownloadOf("places")), "no bundle");
            var source = Open(_red, cache);
            var asset = source.LoadAsync<Sprite>("hero").Preserve(); // the files are there, so Unity is opening the first one now
            var scene = source.AcquireSceneBundleAsync("meadow").Preserve();
            Assert.AreEqual(UniTaskStatus.Pending, asset.Status);

            await source.CloseAsync();
            AssertTheBlueOnesOpen();
            Assert.IsInstanceOf<OperationCanceledException>(await ErrorOf(asset));
            Assert.IsInstanceOf<OperationCanceledException>(await ErrorOf(scene), "nobody gets a scene of a source that is closed");
        });

        [UnityTest]
        public IEnumerator Closing_WaitsForTheAssetThatIsJustBeingTakenOut() => UniTask.ToCoroutine(async () =>
        {
            var source = Open(_red);
            await source.LoadAsync<Sprite>("hero"); // the bundle is open now
            var sun = source.LoadAsync<Sprite>("sun").Preserve();
            Assert.AreEqual(UniTaskStatus.Pending, sun.Status);

            await source.CloseAsync();
            AssertTheBlueOnesOpen();
            Assert.AreEqual(Color.red, ColorOf(await sun), "who has asked gets it");
        });

        [UnityTest]
        public IEnumerator Closing_StopsDownloads() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            var server = new SlowServer();
            var source = Open(_red, cache, server);
            var loads = new[] { source.LoadAsync<Sprite>("hero").AsUniTask(), source.LoadAsync<GameObject>("hut").AsUniTask(),
                source.PreloadAsync(AssetPhase.Deferred).AsUniTask(), source.PreloadPhasesSequentialAsync(AssetPhase.Deferred) }
                .Select(load => load.AsAsyncUnitUniTask().Preserve()).ToArray();
            Assert.Greater(server.Asked, 0);

            await source.CloseAsync();
            foreach (var load in loads) Assert.IsInstanceOf<OperationCanceledException>(await ErrorOf(load));
            Assert.IsTrue(!Directory.Exists(cache) || Directory.GetFiles(cache).Length == 0, "and nothing unfinished stays");
        });

        [UnityTest]
        public IEnumerator Closing_ABundleThatFailsJustThen_IsNoNews() => UniTask.ToCoroutine(async () =>
        {
            var server = new SlowServer { IsBroken = true };
            var source = Open(_red, transport: server);
            var load = source.LoadAsync<Sprite>("hero").Preserve();
            Assert.AreEqual(3, server.Asked, "the last attempt");
            var closing = source.CloseAsync();
            server.Answer();
            await closing;
            Assert.IsInstanceOf<RetryCountExceededException>(await ErrorOf(load), "who has waited hears of it");
            // The log does not: an error there would fail this test.
        });

        [UnityTest]
        public IEnumerator Closing_IsRefusedWhileASceneIsInUse() => UniTask.ToCoroutine(async () =>
        {
            var source = Open(_red);
            var ticket = await source.AcquireSceneBundleAsync("meadow");
            var refused = await ErrorOf(source.CloseAsync());
            Assert.IsInstanceOf<InvalidOperationException>(refused);
            StringAssert.Contains("A scene out of the bundle 'places' is still in use. Unload it first", refused.Message);

            Assert.IsNotNull(await source.LoadAsync<Sprite>("hero"), "nothing has changed");
            source.ReleaseSceneBundle(ticket);
            await source.CloseAsync();
            AssertTheBlueOnesOpen();
            source.ReleaseSceneBundle(ticket); // once too often changes nothing, also now
        });

        [UnityTest]
        public IEnumerator ASceneThatUnityDoesNotLoad_GivesItsBundlesBack() => UniTask.ToCoroutine(async () =>
        {
            var source = Open(_red);
            var error = await ErrorOf(ContentSceneLoader.LoadSceneAsync(source, "meadow", LoadSceneMode.Additive));
            Assert.IsInstanceOf<InvalidOperationException>(error);
            StringAssert.Contains("play mode", error.Message, "Unity loads no scene like that in a test without play mode, and its reason is told");
            CollectionAssert.IsEmpty(source.SnapshotBundleRows());
            await source.CloseAsync();
            AssertTheBlueOnesOpen();
        });

        // ----- other content in a running app -----

        private static readonly AssetLoaderId Me = new AssetLoaderId("me");

        private static AsyncAssetLoadHandle<Sprite> Ask(string picture) => AssetManager.LoadAssetAsync<Sprite>(picture, Me);

        private static UniTask<GameObject> Hut() => AssetManager.InstantiateAsync<GameObject>("hut");

        private static Color ColorOf(GameObject hut) => ColorOf(hut.GetComponent<SpriteRenderer>().sprite);

        private static IEnumerable<string> ReplacedOnes() => ContentMemoryReporter.Capture().Assets
            .Where(a => a.IsReplaced).Select(a => $"{a.Address} x{a.RefCount}").OrderBy(a => a, StringComparer.Ordinal);

        // The core of it: the bundle core has other bytes in the two contents, and the bundle yard has the same ones.
        [UnityTest]
        public IEnumerator AfterAChange_EverybodyGetsTheNextContent_AndWhoHoldsTheOldOneKeepsIt() => UniTask.ToCoroutine(async () =>
        {
            var red = Open(_red);
            AssetManager.RegisterSource(red);
            var redHero = await Ask("hero");
            var redHut = await Hut();
            CollectionAssert.AreEqual(new[] { "core", "yard" }, OpenInUnity());

            await AssetManager.ReplaceSourceAsync(red, Open(_blue));
            CollectionAssert.IsEmpty(OpenInUnity(), "the old ones are closed, and nobody has asked for a new one yet");
            Assert.IsFalse(AssetManager.IsAssetLoaded("hero"));
            Assert.AreEqual((0, 0), (AssetManager.RefCount("hero"), AssetManager.RefCountFor("hero", Me)), "nobody has a new one");

            var blueHero = await Ask("hero");
            var blueHut = await Hut();
            Assert.AreEqual((Color.blue, Color.blue), (ColorOf(blueHero), ColorOf(blueHut)));
            Assert.AreEqual((Color.red, Color.red), (ColorOf(redHero), ColorOf(redHut)));
            Assert.AreEqual((1, 1), (AssetManager.RefCount("hero"), AssetManager.RefCountFor("hero", Me)), "of the new one");

            var report = ContentMemoryReporter.Capture();
            Assert.AreEqual((4, 2), (report.TotalLoadedAssets, report.TotalLoadedBundles));
            CollectionAssert.AreEqual(new[] { "hero x1", "hut x1" }, ReplacedOnes(), "who does not give his back can be found");

            AssetManager.Destroy(blueHut); // the newer one first
            Assert.IsFalse(AssetManager.IsAssetLoaded("hut"), "each copy gives back its own prefab");
            CollectionAssert.AreEqual(new[] { "hero x1", "hut x1" }, ReplacedOnes());
            AssetManager.Destroy(redHut);
            CollectionAssert.AreEqual(new[] { "hero x1" }, ReplacedOnes());
        });

        [UnityTest]
        public IEnumerator WhatIsGivenBackAfterAChange_IsTheOldOne_InEachOfTheFourWays() => UniTask.ToCoroutine(async () =>
        {
            string[] addresses = { "hero", "hut", "moon", "sun" };
            async UniTask<(AsyncAssetLoadHandle<Sprite> Handle, AssetLoader Loader, GameObject Copy)> Take()
            {
                var handle = Ask("hero");
                await handle;
                await Ask("sun");
                var loader = new AssetLoader("screen");
                await loader.LoadAssetAsync<Sprite>("moon");
                return (handle, loader, await Hut());
            }

            void GiveBack((AsyncAssetLoadHandle<Sprite> Handle, AssetLoader Loader, GameObject Copy) taken)
            {
                taken.Handle.Release();
                AssetManager.UnloadAsset("sun", Me);
                taken.Loader.Dispose();
                AssetManager.Destroy(taken.Copy);
            }

            var red = Open(_red);
            AssetManager.RegisterSource(red);
            var before = await Take();
            await AssetManager.ReplaceSourceAsync(red, Open(_blue));
            var after = await Take();
            CollectionAssert.AreEqual(addresses.Select(a => a + " x1"), ReplacedOnes());

            GiveBack(before);
            CollectionAssert.IsEmpty(ReplacedOnes(), "all of the old ones");
            foreach (string address in addresses) Assert.AreEqual(1, AssetManager.RefCount(address), address);
            CollectionAssert.AreEqual(new[] { "core", "yard" }, OpenInUnity(), "and nothing of the new ones");

            GiveBack(after);
            foreach (string address in addresses) Assert.IsFalse(AssetManager.IsAssetLoaded(address), address);
            CollectionAssert.IsEmpty(OpenInUnity());
        });

        [UnityTest]
        public IEnumerator AChangeToContentWithTheSameBundles() => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            var first = Open(_red, cache);
            var second = Open(_red, cache);
            AssetManager.RegisterSource(first);
            var before = await Hut();
            await AssetManager.ReplaceSourceAsync(first, second);
            var after = await Hut();
            Assert.AreEqual((Color.red, Color.red), (ColorOf(before), ColorOf(after)));
            CollectionAssert.AreEquivalent(new[] { "core", "yard" }, second.SnapshotBundleRows().Select(b => b.Name));
            AssetManager.Destroy(before);
            AssetManager.Destroy(after);
        });

        public enum Stage { Downloading, OpeningTheBundle, TakingOutTheAsset }

        [UnityTest]
        public IEnumerator AChangeWhileTwentyLoadsRun_AllOfThemGetTheNextContent([Values] Stage stage) => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            if (stage == Stage.OpeningTheBundle) await Open(_red, cache).PreloadAsync(AssetPhase.Deferred);
            var red = Open(_red, cache, stage == Stage.Downloading ? new SlowServer() : null);
            if (stage == Stage.TakingOutTheAsset) await red.LoadAsync<Sprite>("hero");
            AssetManager.RegisterSource(red);
            var told = new HeardFailures();
            var loads = Enumerable.Range(0, 20).Select(i => Ask(Pictures[i % Pictures.Length])).ToArray();

            await AssetManager.ReplaceSourceAsync(red, Open(_blue));
            foreach (var load in loads) Assert.AreEqual(Color.blue, ColorOf(await load));
            foreach (string picture in Pictures) Assert.AreEqual(4, AssetManager.RefCount(picture), picture);
            CollectionAssert.IsEmpty(told, "nothing has failed. Nothing is in the log either: an error there would fail this test");
            CollectionAssert.IsEmpty(ReplacedOnes());
        });

        public enum Trouble { BrokenServer, DamagedFile }

        // The bundle fails when the change has begun already. Nobody needs it any more, so no picture has a line in the log.
        [UnityTest]
        public IEnumerator ABundleThatFailsDuringAChange_IsNoNews([Values] Trouble trouble) => UniTask.ToCoroutine(async () =>
        {
            string cache = FreshCache();
            var server = new SlowServer { IsBroken = true };
            if (trouble == Trouble.DamagedFile)
            {
                await Open(_red, cache).PreloadAsync(AssetPhase.Deferred);
                File.WriteAllText(Path.Combine(cache, _red.DownloadOf("core")), "damaged");
            }
            var red = Open(_red, cache, server);
            AssetManager.RegisterSource(red);
            var told = new HeardFailures();
            using var log = new HeardInTheLog();
            var loads = Enumerable.Range(0, 20).Select(i => Ask(Pictures[i % Pictures.Length])).ToArray();
            Assert.AreEqual(trouble == Trouble.BrokenServer ? 3 : 0, server.Asked, "the last attempt, or the file is there");

            var change = AssetManager.ReplaceSourceAsync(red, Open(_blue));
            server.Answer();
            await change;
            foreach (var load in loads) Assert.AreEqual(Color.blue, ColorOf(await load));
            CollectionAssert.IsEmpty(told);
            CollectionAssert.IsEmpty(log.Texts.Where(text => text.Contains("[ContentDelivery]")));
            if (trouble == Trouble.DamagedFile) Assert.IsNotEmpty(log.Texts, "Unity itself has refused the file");
        });

        // How a game uses it: it hears of the first failure and goes on with other content.
        [UnityTest]
        public IEnumerator TheFirstFailureStartsTheChange_WhoStillWaitsGetsTheNextContent() => UniTask.ToCoroutine(async () =>
        {
            var server = new SlowServer { IsBroken = true };
            var red = Open(_red, transport: server);
            AssetManager.RegisterSource(red);
            var told = new HeardFailures();
            var change = UniTask.CompletedTask;
            AssetManager.LoadFailed += (_, _) => change = AssetManager.ReplaceSourceAsync(red, Open(_blue));
            var loads = Enumerable.Range(0, 20).Select(i => Ask(Pictures[i % Pictures.Length])).ToArray();

            using var log = new HeardInTheLog();
            server.Answer();
            await UniTask.WaitUntil(() => loads[0].IsDone);
            Assert.AreEqual(1, told.Count, "the others have not failed");
            await change;
            for (int i = 0; i < loads.Length; i++)
            {
                if (i % Pictures.Length == 0) Assert.IsNotNull(await ErrorOf(loads[i]), "this load has failed for all who waited for it");
                else Assert.AreEqual(Color.blue, ColorOf(await loads[i]));
            }
            Assert.AreEqual(Color.blue, ColorOf(await Ask(Pictures[0])), "and works when somebody asks again");

            Assert.AreEqual(2, log.Texts.Count, "not a word of the other four pictures, which needed the same bundle");
            StringAssert.Contains("The bundle 'core' did not come", log.Texts[0]);
            StringAssert.Contains($"Load failed for '{Pictures[0]}' as Sprite: the bundle 'core' did not come", log.Texts[1]);
        });

        [UnityTest]
        public IEnumerator AChangeDuringAChange() => UniTask.ToCoroutine(async () =>
        {
            var red = Open(_red);
            var never = new SlowServer();
            var second = Open(_red, transport: never);
            var blue = Open(_blue);
            AssetManager.RegisterSource(red);
            await Ask("hero");
            var sun = Ask("sun"); // is just being taken out of the bundle

            var first = AssetManager.ReplaceSourceAsync(red, second);
            var moon = Ask("moon");
            var last = AssetManager.ReplaceSourceAsync(second, blue);
            var star = Ask("star");
            await UniTask.WhenAll(first, last);
            foreach (var load in new[] { sun, moon, star }) Assert.AreEqual(Color.blue, ColorOf(await load));
            Assert.AreEqual(0, never.Asked, "nobody has loaded anything of the one in between");

            // And once more, when all is quiet.
            await AssetManager.ReplaceSourceAsync(blue, Open(_red));
            Assert.AreEqual(Color.red, ColorOf(await Ask("sun")));
            CollectionAssert.AreEqual(new[] { "hero x1", "moon x1", "star x1", "sun x1" }, ReplacedOnes(), "of two contents");
            Assert.IsInstanceOf<ArgumentException>(await ErrorOf(AssetManager.ReplaceSourceAsync(blue, Open(_blue))), "it is gone");
        });

        [UnityTest]
        public IEnumerator AChangeBackToTheFirstSource_IsRefused_BecauseThatOneIsClosed() => UniTask.ToCoroutine(async () =>
        {
            var red = Open(_red);
            var blue = Open(_blue);
            AssetManager.RegisterSource(red);
            var change = AssetManager.ReplaceSourceAsync(red, blue);
            StringAssert.Contains("closed for good", (await ErrorOf(AssetManager.ReplaceSourceAsync(blue, red).AsAsyncUnitUniTask())).Message, "while it is being closed");
            await change;
            Assert.IsInstanceOf<ArgumentException>(await ErrorOf(AssetManager.ReplaceSourceAsync(blue, red).AsAsyncUnitUniTask()), "and later");
            Assert.AreEqual(Color.blue, ColorOf(await Ask("hero")), "the content that works is still in use");
        });

        // The red pictures in memory. Those of the project are blue since the second build, so these came out of a bundle.
        private static Texture2D[] RedPictures() => Resources.FindObjectsOfTypeAll<Texture2D>()
            .Where(t => Pictures.Contains(t.name) && t.isReadable && t.GetPixel(8, 8) == Color.red).ToArray();

        // Garbage of a game that keeps the finalizers busy. Those of Unity's loads can come after it.
        private sealed class SlowToGo
        {
            public static int Gone;

            ~SlowToGo()
            {
                Thread.Sleep(100);
                Interlocked.Increment(ref Gone);
            }
        }

        [UnityTest]
        public IEnumerator AfterAChange_WhatIsOnTheScreenStays_AndWhatNobodyHoldsIsFree() => UniTask.ToCoroutine(async () =>
        {
            var before = RedPictures(); // of other tests
            string Alive() => string.Join(", ", RedPictures().Except(before).Select(t => t.name).OrderBy(n => n, StringComparer.Ordinal));
            var red = Open(_red);
            AssetManager.RegisterSource(red);
            var screen = new GameObject("screen").AddComponent<SpriteRenderer>();
            screen.sprite = await Ask("hero");
            await Ask("moon");
            await Ask("cloud");
            AssetManager.UnloadAsset("hero", Me); // the screen shows it all the same
            AssetManager.UnloadAsset("cloud", Me);
            Ask("sun").Release();
            var star = Ask("star"); // is just being taken out of the bundle
            Assert.AreEqual(AssetLoadingStatus.LoadingAsset, star.Status);
            SlowToGo.Gone = 0;
            for (int i = 0; i < 5; i++) new SlowToGo();

            await AssetManager.ReplaceSourceAsync(red, Open(_blue));
            Assert.GreaterOrEqual(SlowToGo.Gone, 4, "the call waits for the finalizers");
            Assert.AreEqual("hero, moon", Alive(), "one is on the screen, one was not given back");
            Assert.AreEqual(Color.red, ColorOf(screen.sprite));

            AssetManager.UnloadAsset("moon", Me);
            Object.DestroyImmediate(screen.gameObject);
            await Resources.UnloadUnusedAssets();
            Assert.AreEqual("", Alive(), "what is given back later is free after the next clean-up of Unity");
            Assert.AreEqual(Color.blue, ColorOf(await star));
        });

        [UnityTest]
        public IEnumerator AChangeEndsTheGraceTimeOfTheOldContent_ButNotOfTheNext() => UniTask.ToCoroutine(async () =>
        {
            AssetManager.DeferredUnloadFrames = 1000;
            var red = Open(_red);
            AssetManager.RegisterSource(red);
            await Ask("hero");
            AssetManager.UnloadAsset("hero", Me);
            Assert.IsTrue(AssetManager.IsAssetLoaded("hero"), "it stays for a while");
            int then = Time.frameCount;

            await AssetManager.ReplaceSourceAsync(red, Open(_blue));
            Assert.IsFalse(AssetManager.IsAssetLoaded("hero"), "nobody can ask for it again");
            CollectionAssert.IsEmpty(ReplacedOnes());
            Assert.AreEqual(Color.blue, ColorOf(await Ask("hero")));
            AssetManager.PumpDeferredUnloads(then + 1000);
            Assert.IsTrue(AssetManager.IsAssetLoaded("hero"), "the time of the old one says nothing about this one");

            AssetManager.UnloadAsset("hero", Me);
            Assert.IsTrue(AssetManager.IsAssetLoaded("hero"), "it stays for a while too");
            AssetManager.FlushDeferredUnloads();
            CollectionAssert.IsEmpty(OpenInUnity());
        });

        [UnityTest]
        public IEnumerator AChangeIsRefusedWhileASceneIsInUse() => UniTask.ToCoroutine(async () =>
        {
            var red = Open(_red);
            var blue = Open(_blue);
            AssetManager.RegisterSource(red);
            var ticket = await red.AcquireSceneBundleAsync("meadow");
            var hero = await Ask("hero");
            var refused = await ErrorOf(AssetManager.ReplaceSourceAsync(red, blue));
            Assert.IsInstanceOf<InvalidOperationException>(refused);
            StringAssert.Contains("A scene out of the bundle 'places' is still in use", refused.Message);
            Assert.AreSame(hero, await Ask("hero"), "nothing has changed");
            Assert.AreEqual(Color.red, ColorOf(await Ask("sun")), "and it can go on");

            default(LoadedContentScene).ReleaseBundleOnly(); // one that was never loaded holds nothing
            new LoadedContentScene(red, ticket, default).ReleaseBundleOnly(); // as a game does it that has unloaded the scene itself
            await AssetManager.ReplaceSourceAsync(red, blue);
            ticket = await blue.AcquireSceneBundleAsync("meadow");
            Assert.IsTrue(ticket.IsValid, "a scene of the next content opens");
            blue.ReleaseSceneBundle(ticket);
        });

        [UnityTest]
        public IEnumerator AnAddressThatNobodyKnows_FailsOnce_AlsoDuringAChange() => UniTask.ToCoroutine(async () =>
        {
            var red = Open(_red);
            AssetManager.RegisterSource(red);
            var told = new HeardFailures();
            var before = Ask("ghost");
            var change = AssetManager.ReplaceSourceAsync(red, Open(_blue));
            var during = Ask("ghost");
            var other = Ask("phantom");
            await change;
            Assert.IsNull(await before);
            Assert.IsNull(await during);
            Assert.IsNull(await other);
            CollectionAssert.AreEquivalent(new[] { "ghost: nobody has it", "phantom: nobody has it" }, told);
        });
    }
}
