using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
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
    /// The folder inside of the app has one definition: the build fills it, the catalog is read from it, and the bundles are
    /// opened in it. The server is asked for what the app does not have there.
    /// </summary>
    public sealed class EmbeddedFolderTests
    {
        private string _root, _cache;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Application.temporaryCachePath, "pf_cd_folder_" + Guid.NewGuid().ToString("N"));
            _cache = Path.Combine(_root, "cache");
        }

        [TearDown]
        public void TearDown()
        {
            // The start of an app registers its source and the hook for atlases, and both would stay for the other tests.
            AssetManager.ResetForTests();
            SpriteAtlasBinder.Disable();
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public void TheFolder_LiesInStreamingAssets_OneForEachPlatform() => Assert.AreEqual(
            Path.Combine(Application.streamingAssetsPath, "PFoundContent", "AssetBundles", "Android"), ContentPlatform.GetEmbeddedAssetBundlePath("Android"));

        /// <summary>Has its bundles in every folder, and remembers where it was asked for them.</summary>
        private sealed class EveryFolderServer : IDownloadTransport
        {
            private readonly Dictionary<string, byte[]> _bundles = new Dictionary<string, byte[]>();
            public readonly List<string> Asked = new List<string>();

            /// <summary>Returns the hash, which is the name of the file.</summary>
            public string Put(string content)
            {
                byte[] bundle = Encoding.UTF8.GetBytes(content);
                string hash = new XxHash3ContentHasher().Compute(bundle);
                _bundles.Add(hash, bundle);
                return hash;
            }

            public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default)
            {
                Asked.Add(url);
                return _bundles.TryGetValue(url.Substring(url.LastIndexOf('/') + 1), out byte[] bundle)
                    ? Task.FromResult(bundle)
                    : Task.FromException<byte[]>(new NetworkException("no such file"));
            }

            public async Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default) =>
                File.WriteAllBytes(destinationPath, await DownloadBytesAsync(url, cancellationToken));
        }

        [UnityTest]
        public IEnumerator StartOfAnApp_AsksTheServerOnlyForWhatTheAppDoesNotHave() => UniTask.ToCoroutine(async () =>
        {
            var server = new EveryFolderServer();
            string shipped = server.Put("shipped with the app"), published = server.Put("published on the server");
            var catalog = new Catalog(
                new[]
                {
                    new CatalogBundle { Name = "shipped", Hash = shipped, Local = true },
                    new CatalogBundle { Name = "published", Hash = published },
                },
                new[]
                {
                    new CatalogAsset { Address = "hero", Bundle = "shipped", AssetName = "hero", Phase = (int)AssetPhase.Essential },
                    new CatalogAsset { Address = "forest", Bundle = "published", AssetName = "forest", Phase = (int)AssetPhase.Essential },
                });

            // As the platform folder an absolute path leads to the folder of the test, so the real StreamingAssets stay as they are.
            string inside = Path.Combine(_root, "inside");
            Directory.CreateDirectory(inside);
            File.WriteAllBytes(Path.Combine(inside, "catalog.lzma"), CatalogBinary.Write(catalog));
            File.WriteAllText(Path.Combine(inside, AssetBundleLayout.EmbeddedCatalogPointerFileName), "catalog.lzma");

            var start = await ContentDeliveryBootstrap.InitializeWithFallbackAsync(
                new RemoteContentConfig("https://nobody.invalid", "Android", catalogFileName: null),
                new ContentServiceOptions { PlatformFolder = inside, CacheDirectory = _cache, Transport = server });
            Assert.IsTrue(start.Success, start.Error);
            CollectionAssert.Contains(AssetManager.Sources, start.Source, "the app loads from it");
            Assert.IsTrue(SpriteAtlasBinder.IsEnabled, "and Unity gets the atlases out of it");
            server.Asked.Clear(); // the pointer, which is not there
            await start.Source.PreloadPhasesSequentialAsync(AssetPhase.Essential);

            CollectionAssert.AreEqual(new[] { "https://nobody.invalid/AssetBundles/Android/" + published }, server.Asked);
            CollectionAssert.AreEqual(new[] { Path.Combine(_cache, published) }, Directory.GetFiles(_cache), "the shipped one is not copied");
        });
    }
}
