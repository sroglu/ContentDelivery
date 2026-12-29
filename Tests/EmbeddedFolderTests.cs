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
    /// The folder inside of the app has one definition. As a path the build fills it and the catalog is read from it, as a
    /// URL it is where Local bundles come from. When the two disagree, only a device shows it.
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
        public void PathAndUrl_AreTheSameFolder()
        {
            string path = ContentPlatform.GetEmbeddedAssetBundlePath("Android");
            Assert.AreEqual(Path.Combine(Application.streamingAssetsPath, "PFoundContent", "AssetBundles", "Android"), path);
            Assert.AreEqual(Path.GetFullPath(path), new Uri(ContentPlatform.GetEmbeddedAssetBundleUrl("Android")).LocalPath);
        }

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
        public IEnumerator LocalBundle_ComesFromThatFolder_WhenNobodyNamesAnother() => UniTask.ToCoroutine(async () =>
        {
            var server = new EveryFolderServer();
            string hash = server.Put("shipped with the app");
            var catalog = new Catalog(
                new[] { new CatalogBundle { Name = "shipped", Hash = hash, Local = true } },
                new[] { new CatalogAsset { Address = "hero", Bundle = "shipped", AssetName = "hero", Phase = (int)AssetPhase.Essential } });

            var source = new RemoteBundleAssetSource(catalog, server, _cache, baseUrl: "https://nobody.invalid");
            await source.PreloadPhasesSequentialAsync(AssetPhase.Essential);

            CollectionAssert.AreEqual(new[] { ContentPlatform.GetEmbeddedAssetBundleUrl() + "/" + hash }, server.Asked);
        });

        [UnityTest]
        public IEnumerator StartOfAnApp_AsksForEveryBundleWhereTheBuildHasPutIt() => UniTask.ToCoroutine(async () =>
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
            server.Asked.Clear(); // the pointer, which is not there
            await start.Source.PreloadPhasesSequentialAsync(AssetPhase.Essential);

            CollectionAssert.AreEqual(
                new[] { new Uri(inside).AbsoluteUri + "/" + shipped, "https://nobody.invalid/AssetBundles/Android/" + published },
                server.Asked);
        });
    }
}
