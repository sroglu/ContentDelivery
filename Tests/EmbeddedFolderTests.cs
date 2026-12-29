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
        private string _cache;

        [SetUp]
        public void SetUp() =>
            _cache = Path.Combine(Application.temporaryCachePath, "pf_cd_folder_" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_cache)) Directory.Delete(_cache, true);
        }

        [Test]
        public void PathAndUrl_AreTheSameFolder()
        {
            string path = ContentPlatform.GetEmbeddedAssetBundlePath("Android");
            Assert.AreEqual(Path.Combine(Application.streamingAssetsPath, "PFoundContent", "AssetBundles", "Android"), path);
            Assert.AreEqual(Path.GetFullPath(path), new Uri(ContentPlatform.GetEmbeddedAssetBundleUrl("Android")).LocalPath);
        }

        /// <summary>Has one bundle under every address, and remembers what it was asked for.</summary>
        private sealed class OneBundleServer : IDownloadTransport
        {
            public readonly byte[] Bundle = Encoding.UTF8.GetBytes("shipped with the app");
            public readonly List<string> Asked = new List<string>();

            public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default)
            {
                Asked.Add(url);
                return Task.FromResult(Bundle);
            }

            public Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default) =>
                throw new NotSupportedException();
        }

        [UnityTest]
        public IEnumerator LocalBundle_ComesFromThatFolder_WhenNobodyNamesAnother() => UniTask.ToCoroutine(async () =>
        {
            var server = new OneBundleServer();
            string hash = new XxHash3ContentHasher().Compute(server.Bundle);
            var catalog = new Catalog(
                new[] { new CatalogBundle { Name = "shipped", Hash = hash, Local = true } },
                new[] { new CatalogAsset { Address = "hero", Bundle = "shipped", AssetName = "hero", Phase = (int)AssetPhase.Essential } });

            var source = new RemoteBundleAssetSource(catalog, server, _cache, baseUrl: "https://nobody.invalid");
            await source.PreloadPhasesSequentialAsync(AssetPhase.Essential);

            CollectionAssert.AreEqual(new[] { ContentPlatform.GetEmbeddedAssetBundleUrl() + "/" + hash }, server.Asked);
        });
    }
}
