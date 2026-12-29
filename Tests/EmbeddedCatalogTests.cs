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

        // As the platform folder an absolute path leads to the folder of the test, so the real StreamingAssets stay as they are.
        private UniTask<CatalogResolveResult> Resolve(string origin, IDownloadTransport server) =>
            RemoteCatalogResolver.ResolveAsync(
                new RemoteContentConfig(origin, "Android", catalogFileName: null),
                new ContentServiceOptions { PlatformFolder = _folder, CacheDirectory = Path.Combine(_folder, "cache"), Transport = server });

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
    }
}
