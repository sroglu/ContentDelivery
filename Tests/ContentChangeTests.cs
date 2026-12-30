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
using UnityEngine.TestTools;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Editor;
using PFound.ContentDelivery.Transport;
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

            public string FileOf(string bundle) => Path.Combine(Server, Catalog.AllBundles.Single(b => b.Name == bundle).Hash);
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
            string[] open = OpenInUnity();
            foreach (var bundle in AssetBundle.GetAllLoadedAssetBundles().Where(IsOurs).ToArray()) bundle.Unload(true); // for the next test
            CollectionAssert.IsEmpty(open, "every test closes what it has opened");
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
            string path = $"{Folder}/{name}.png";
            var picture = new Texture2D(16, 16);
            picture.SetPixels(Enumerable.Repeat(color, 16 * 16).ToArray());
            File.WriteAllBytes(path, picture.EncodeToPNG());
            Object.DestroyImmediate(picture);
            AssetDatabase.ImportAsset(path);

            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.isReadable = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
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
            content.Catalog, transport ?? new UnityWebRequestTransport(), cache ?? FreshCache(), new Uri(content.Server).AbsoluteUri);

        private string FreshCache() => Path.Combine(Root, "cache", Guid.NewGuid().ToString("N"));

        private static bool IsOurs(AssetBundle bundle) => bundle.name == "core" || bundle.name == "yard" || bundle.name == "places";

        private static string[] OpenInUnity() => AssetBundle.GetAllLoadedAssetBundles().Where(IsOurs).Select(b => b.name).OrderBy(n => n).ToArray();

        // What the closing is for: the bundles of the other content can be opened now. Unity says no as long as one of the same
        // name is open or on its way.
        private void AssertTheBlueOnesOpen()
        {
            CollectionAssert.IsEmpty(OpenInUnity());
            foreach (string name in new[] { "core", "yard", "places" })
            {
                var bundle = AssetBundle.LoadFromFile(_blue.FileOf(name));
                Assert.IsNotNull(bundle, name);
                bundle.Unload(true);
            }
        }

        private static Color ColorOf(Sprite sprite) => sprite.texture.GetPixel(8, 8);

        private static async UniTask<Exception> ErrorOf<T>(UniTask<T> load)
        {
            try { await load; }
            catch (Exception e) { return e; }
            return null;
        }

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
                await ErrorOf(source.PreloadAsync(AssetPhase.Deferred)), await ErrorOf(source.PreloadPhasesSequentialAsync(AssetPhase.Deferred).AsAsyncUnitUniTask()),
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
            var refused = await ErrorOf(source.CloseAsync().AsAsyncUnitUniTask());
            Assert.IsInstanceOf<InvalidOperationException>(refused);
            StringAssert.Contains("A scene out of the bundle 'places' is still in use. Unload it first", refused.Message);

            Assert.IsNotNull(await source.LoadAsync<Sprite>("hero"), "nothing has changed");
            source.ReleaseSceneBundle(ticket);
            await source.CloseAsync();
            AssertTheBlueOnesOpen();
            source.ReleaseSceneBundle(ticket); // once too often changes nothing, also now
        });
    }
}
